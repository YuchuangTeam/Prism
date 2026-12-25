using System.Text;
using System.Text.Json;

namespace Prism;

// Each request uses the selected service's native message and tool format. A follow-up
// replays only the current turn's provider-specific tool / reasoning blocks.
internal static class ModelProtocol {
    public static Dictionary<string,object> Request(RemoteModel? remote,string model,List<object> messages,object[] tools,int limit,string system=""){
        var body=new Dictionary<string,object>{{"model",model},{"stream",true}};
        var protocol=remote?.Protocol??"chat";
        if(protocol=="responses"){
            body["input"]=messages;
            body["store"]=false;
            if(system!="")body["instructions"]=system;
            if(limit>0)body["max_output_tokens"]=limit;
            if(tools.Length>0)body["include"]=new[]{"reasoning.encrypted_content"};
        }else if(protocol=="messages"){
            body["messages"]=messages;
            if(system!="")body["system"]=system;
            body["max_tokens"]=limit>0?limit:4096;
        }else{
            body["messages"]=system==""?messages:new object[]{new{role="system",content=system}}.Concat(messages).ToArray();
            if(remote==null)body["stream_options"]=new{include_usage=true};
            if(limit>0)body[remote!=null&&(model.StartsWith("gpt-5")||model.StartsWith("o1")||model.StartsWith("o3")||model.StartsWith("o4"))?"max_completion_tokens":"max_tokens"]=limit;
        }
        if(tools.Length>0){
            if(protocol=="chat"){
                body["tools"]=tools;
                body["tool_choice"]="auto";
            }else body["tools"]=tools.Select(tool=>{
                var f=JsonSerializer.SerializeToElement(tool).Get("function");
                var name=f.S("name");var description=f.S("description");var schema=f.Get("parameters");
                return protocol=="messages"?(object)new{name,description,input_schema=schema}:new{type="function",name,description,parameters=schema,strict=false};
            }).ToArray();
        }
        return body;
    }

    public static void Followup(string protocol,List<object> messages,Completion reply,Call[] calls,string[] results){
        if(protocol=="responses"){
            messages.AddRange(reply.ReasoningItems);
            if(reply.Body.Length>0)messages.Add(new{role="assistant",content=reply.Body.ToString()});
            foreach(var call in calls)messages.Add(new{type="function_call",call_id=call.Id,name=call.Name,arguments=call.Args});
            for(int i=0;i<calls.Length;i++)messages.Add(new{type="function_call_output",call_id=calls[i].Id,output=results[i]});
        }else if(protocol=="messages"){
            var content=new List<object>(reply.ReasoningItems);
            if(reply.Body.Length>0)content.Add(new{type="text",text=reply.Body.ToString()});
            foreach(var call in calls)content.Add(new{type="tool_use",id=call.Id,name=call.Name,input=JsonSerializer.Deserialize<JsonElement>(call.Args)});
            messages.Add(new{role="assistant",content});
            messages.Add(new{role="user",content=calls.Select((c,i)=>new{type="tool_result",tool_use_id=c.Id,content=results[i]}).ToArray()});
        }else{
            var assistant=new Dictionary<string,object>{
                ["role"]="assistant",["content"]=reply.Body.ToString(),
                ["tool_calls"]=calls.Select(c=>new{id=c.Id,type="function",function=new{name=c.Name,arguments=c.Args}}).ToArray()
            };
            if(reply.Reasoning.Length>0)assistant["reasoning_content"]=reply.Reasoning.ToString();
            messages.Add(assistant);
            for(int i=0;i<calls.Length;i++)messages.Add(new{role="tool",tool_call_id=calls[i].Id,name=calls[i].Name,content=results[i]});
        }
    }

    public static async Task<Completion> Read(HttpResponseMessage response,string protocol,Action<string,string> delta,CancellationToken ct){
        using var stream=new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        var reply=new Completion(delta);
        if(response.Content.Headers.ContentType?.MediaType=="application/json"){
            using var doc=JsonDocument.Parse(await stream.ReadToEndAsync(ct));
            reply.Accept(protocol,doc.RootElement,true);
        }else{
            while(await stream.ReadLineAsync(ct) is {} line){
                if(!line.StartsWith("data:",StringComparison.Ordinal))continue;
                var data=line[5..].Trim();
                if(data=="[DONE]"){reply.Done=true;break;}
                if(data=="")continue;
                using var doc=JsonDocument.Parse(data);
                reply.Accept(protocol,doc.RootElement,false);
                if(reply.Done)break;
            }
        }
        ct.ThrowIfCancellationRequested();
        if(!reply.Done&&reply.Finish=="")throw new IOException(T("推理连接意外中断，已保留收到的内容。","The connection was interrupted. The partial reply has been kept."));
        return reply;
    }

    internal sealed class Completion(Action<string,string> delta){
        sealed class Chunk {
            public string Id="",Name="";
            public readonly StringBuilder Arguments=new();
        }
        readonly SortedDictionary<long,Chunk> calls=new();
        public readonly StringBuilder Body=new(),Reasoning=new();
        public readonly List<object> ReasoningItems=new();
        readonly StringBuilder thinking=new(),signature=new();
        public string Finish="";
        public bool Done;
        public long Prompt,Generated,Total;
        public long? Cached;
        public double Seconds;
        public Call[] Calls()=>calls.Values.Select(c=>new Call(c.Id!=""?c.Id:"call_"+Guid.NewGuid().ToString("N"),
            c.Name,c.Arguments.Length==0?"{}":c.Arguments.ToString())).ToArray();
        void Tool(long index,string id,string name,string args,bool complete=false){
            if(!calls.TryGetValue(index,out var call))calls.Add(index,call=new());
            if(id!="")call.Id=id;
            if(complete){if(name!="")call.Name=name;call.Arguments.Clear();}
            else call.Name+=name;
            call.Arguments.Append(args);
            if(calls.Count>10||call.Arguments.Length>32768||call.Name.Length>256)throw new InvalidDataException(T("工具调用数量或参数过长。","Too many tool calls or oversized arguments."));
        }
        void Emit(string text,string reason=""){
            if(text.Length+reason.Length==0)return;
            Body.Append(text);Reasoning.Append(reason);
            delta(text,reason);
        }
        void Usage(JsonElement u){
            if(u.ValueKind!=JsonValueKind.Object)return;
            if(u.N("completion_tokens")>0)Generated=u.N("completion_tokens");
            if(u.N("output_tokens")>0)Generated=u.N("output_tokens");
            if(u.N("prompt_tokens")>0)Prompt=u.N("prompt_tokens");
            if(u.Get("input_tokens").ValueKind==JsonValueKind.Number)
                Prompt=u.N("input_tokens")+u.N("cache_read_input_tokens")+u.N("cache_creation_input_tokens");
            if(u.N("total_tokens")>0)Total=u.N("total_tokens");
            foreach(var n in new[]{u.Get("prompt_tokens_details").Get("cached_tokens"),u.Get("input_tokens_details").Get("cached_tokens"),u.Get("cache_read_input_tokens")})
                if(n.ValueKind==JsonValueKind.Number&&n.TryGetInt64(out var cached))Cached=cached;
        }
        public void Accept(string protocol,JsonElement part,bool full){
            var kind=part.S("type");
            if(kind is "error" or "response.failed"||part.Get("error").ValueKind is JsonValueKind.Object or JsonValueKind.String)
                throw new InvalidOperationException(T("模型服务返回错误，请检查模型、上下文和接口参数。","The model service returned an error. Check the model, context and API settings."));
            Usage(part.Get("usage"));
            if(protocol=="responses")Responses(part,kind,full);
            else if(protocol=="messages")Messages(part,kind,full);
            else {
                if(part.Get("timings").Get("predicted_ms") is {ValueKind:JsonValueKind.Number} ms)Seconds=ms.GetDouble()/1000;
                var choice=part.Get("choices").Rows().FirstOrDefault();
                if(choice.S("finish_reason") is {Length:>0} f)Finish=f;
                var d=choice.Get(full?"message":"delta");
                Emit(d.S("content"),d.S("reasoning_content") is {Length:>0} r?r:d.S("reasoning"));
                int at=0;
                foreach(var call in d.Get("tool_calls").Rows()){
                    var func=call.Get("function");
                    Tool(full?at++:call.N("index"),call.S("id"),func.S("name"),func.S("arguments"));
                }
                if(full)Done=true;
            }
        }
        void Responses(JsonElement p,string kind,bool full){
            var index=p.N("output_index");
            var item=p.Get("item");
            switch(kind){
                case "response.output_text.delta":case "response.refusal.delta":Emit(p.S("delta"));return;
                case "response.reasoning_summary_text.delta":case "response.reasoning_text.delta":Emit("",p.S("delta"));return;
                case "response.output_item.added" when item.S("type")=="function_call":
                    Tool(index,item.S("call_id"),item.S("name"),item.S("arguments"));return;
                case "response.function_call_arguments.delta":Tool(index,"","",p.S("delta"));return;
                case "response.function_call_arguments.done":Tool(index,"","",p.S("arguments"),true);return;
                case "response.output_item.done":
                    if(item.S("type")=="function_call")Tool(index,item.S("call_id"),item.S("name"),item.S("arguments"),true);
                    if(item.S("type")=="reasoning")ReasoningItems.Add(item.Clone());
                    return;
            }
            if(!full&&kind is not ("response.completed" or "response.incomplete"))return;
            var response=full?p:p.Get("response");
            Usage(response.Get("usage"));
            Finish=kind=="response.incomplete"||response.S("status")=="incomplete"?"length":"stop";
            bool needText=Body.Length==0,needCalls=calls.Count==0,needReason=ReasoningItems.Count==0;
            int i=0;
            foreach(var output in response.Get("output").Rows()){
                if(needText&&output.S("type")=="message")foreach(var block in output.Get("content").Rows())Emit(block.S("text"));
                if(needCalls&&output.S("type")=="function_call")Tool(i,output.S("call_id"),output.S("name"),output.S("arguments"),true);
                if(needReason&&output.S("type")=="reasoning")ReasoningItems.Add(output.Clone());
                i++;
            }
            Done=true;
        }
        void Messages(JsonElement p,string kind,bool full){
            void Start(JsonElement block,long index){
                switch(block.S("type")){
                    case "text":Emit(block.S("text"));break;
                    case "thinking":
                        thinking.Clear().Append(block.S("thinking"));signature.Clear().Append(block.S("signature"));
                        Emit("",block.S("thinking"));break;
                    case "redacted_thinking":ReasoningItems.Add(block.Clone());break;
                    case "tool_use":
                        var input=block.Get("input");
                        Tool(index,block.S("id"),block.S("name"),input.ValueKind==JsonValueKind.Object&&input.EnumerateObject().Any()?input.GetRawText():"");
                        break;
                }
            }
            void End(){
                if(signature.Length>0)ReasoningItems.Add(new{type="thinking",thinking=thinking.ToString(),signature=signature.ToString()});
                thinking.Clear();signature.Clear();
            }
            var d=p.Get("delta");
            switch(kind){
                case "message_start":Usage(p.Get("message").Get("usage"));break;
                case "content_block_start":Start(p.Get("content_block"),p.N("index"));break;
                case "content_block_delta":
                    if(d.S("type")=="input_json_delta")Tool(p.N("index"),"","",d.S("partial_json"));
                    if(d.S("type")=="signature_delta")signature.Append(d.S("signature"));
                    thinking.Append(d.S("thinking"));
                    Emit(d.S("text"),d.S("thinking"));break;
                case "content_block_stop":End();break;
                case "message_stop":Done=true;break;
            }
            if(full){
                int index=0;
                foreach(var block in p.Get("content").Rows()){Start(block,index++);End();}
                Done=true;
            }
            var finish=(full?p:d).S("stop_reason");
            if(finish!="")Finish=finish=="max_tokens"?"length":finish;
        }
    }
}
