using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Prism;

internal static class GoalTests {
    static void Check(bool ok,string message){
        if(!ok)throw new Exception(message);
        Console.WriteLine("OK "+message);
    }
    static HttpResponseMessage Reply(object data)=>new(HttpStatusCode.OK){Content=JsonContent.Create(data)};
    static HttpResponseMessage Text(string content,string finish_reason="stop")=>Reply(new{
        choices=new[]{new{finish_reason,message=new{content}}},usage=new{prompt_tokens=90,completion_tokens=10,total_tokens=100}
    });
    static HttpResponseMessage Calculations(int first,int count)=>Reply(new{
        choices=new[]{new{finish_reason="tool_calls",message=new{content="Checking more items",
            tool_calls=Enumerable.Range(first,count).Select(i=>new{id="calc"+i,type="function",
                function=new{name="calculate",arguments=JsonSerializer.Serialize(new{expression=$"{i}+1"})}})
        }}}
    });
    sealed class Model:HttpMessageHandler {
        public int Window=16384;
        public readonly Queue<int> PromptCounts=new();
        public readonly Queue<HttpResponseMessage> Replies=new();
        public readonly List<JsonElement> Requests=new();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            switch(request.RequestUri!.AbsolutePath){
                case "/api/native":return Reply(new{instances=new[]{new{model="test",apiModelId="test",status="ready",context=Window}}});
                case "/api/prompt-count":return Reply(new{count=PromptCounts.TryDequeue(out int n)?n:100,limit=Window});
                case "/v1/chat/completions":
                    Requests.Add(await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken:ct));
                    return Replies.Dequeue();
                default:throw new Exception("Unexpected test request");
            }
        }
    }
    // Run the same request loop used by the UI, including the tokenizer,
    // tool result, tool-free summarization call, and resumed completion.
    static async Task VerifyCompression(Store store,string id){
        var model=new Model{Window=262144};
        using var client=new HttpClient(model){BaseAddress=new Uri("http://localhost/")};
        var summaries=new List<JsonElement>();
        var agent=new Agent(new Strata(client),store,new Consent(),(kind,value)=>{
            if(kind=="summarized")summaries.Add(JsonSerializer.SerializeToElement(value,Store.Json));
        });
        var history=new[]{new{role="user",text="first prompt"},new{role="assistant",text="first answer"},
            new{role="user",text="recent prompt"},new{role="assistant",text="recent answer"},new{role="user",text="current question"}};
        Task<object> Run(bool enabled=true)=>agent.Chat(JsonSerializer.SerializeToElement(new{chatId=id,model="test",messages=history,
            compression=new{enabled,thresholdRatio=.9}}),CancellationToken.None);
        model.PromptCounts.Enqueue(235929);
        model.PromptCounts.Enqueue(235930);
        model.Replies.Enqueue(Calculations(4,1));
        model.Replies.Enqueue(Text("early summary"));
        model.Replies.Enqueue(Text("done"));
        await Run();
        Check(model.Requests.Count==3&&model.Requests[0].N("max_tokens")==26151&&model.Requests[0].TryGetProperty("tools",out _)&&
            !model.Requests[1].TryGetProperty("tools",out _)&&summaries.Count==1&&summaries[0].N("input")==235930&&
            summaries[0].N("threshold")==235930&&summaries[0].N("count")==2,"90% starts at 235930 after tool results, not at 235929");
        var sent=model.Requests[2].Get("messages").Rows().ToArray();
        Check(sent.Any(m=>m.S("content")=="early summary")&&!sent.Any(m=>m.S("content")=="first answer")&&
            sent.Any(m=>m.S("content")=="recent answer")&&sent.Any(m=>m.S("content")=="current question")&&
            sent.Any(m=>m.S("role")=="tool"&&m.S("content")=="5"),"compaction preserves recent text and the pending tool exchange");
        model.PromptCounts.Enqueue(235930);
        model.Replies.Enqueue(Text("done"));
        await Run(false);
        Check(summaries.Count==1&&model.Requests.Count==4&&model.Requests[3].Get("messages").Rows().Any(m=>m.S("content")=="first answer"),
            "disabled auto compaction keeps full history at threshold");
        model.PromptCounts.Enqueue(235930);
        model.Replies.Enqueue(Text("partial","length"));
        try{await Run();throw new Exception("published incomplete summary");}
        catch(InvalidDataException){Check(summaries.Count==1,"incomplete automatic summary never publishes a marker");}
    }
    static async Task VerifySteering(Store store,string id){
        var model=new Model();
        using var client=new HttpClient(model){BaseAddress=new Uri("http://localhost/")};
        using var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var input=new TurnInput(id,"turn1");
        var payload=JsonSerializer.SerializeToElement(new{chatId=id,model="test",messages=new[]{new{role="user",text="Original task"}},
            goal=new{state="running",text="Use the latest constraint",rounds=2}});
        JsonElement Update(string key,string text,string turnId="turn1",string? chatId=null)=>
            JsonSerializer.SerializeToElement(new{turnId,chatId=chatId??id,id=key,text,
                files=key=="a"?[new{name="constraint.txt",text="extra context"}]:Array.Empty<object>()});
        Check(!input.Add(Update("a","stale","turn0"))&&!input.Add(Update("a","wrong chat",chatId:"other")),
            "steering rejects a stale turn and another chat");
        var events=new List<string>();
        var agent=new Agent(new Strata(client),store,new Consent(),(kind,value)=>{
            if(kind=="delta"){
                var part=JsonSerializer.SerializeToElement(value,Store.Json);
                events.Add(part.S("reason")+part.S("text"));
                if(part.S("reason")=="think"){
                    Check(input.Add(Update("a","constraint one"))&&!input.Add(Update("a","duplicate")),
                        "steering accepts a clarification exactly once while thinking");
                }
                if(part.S("text")=="start")input.Add(Update("b","constraint two"));
            }
            if(kind=="steered")events.Add("sent "+value);
            if(kind=="goalRoundCompleted")events.Add("round "+value);
        }){Input=input};
        model.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""
            data: {"choices":[{"delta":{"reasoning_content":"think"}}]}
            data: {"choices":[{"delta":{"content":"start"}}]}
            data: {"choices":[{"delta":{"content":" end"},"finish_reason":"stop"}]}
            data: [DONE]
            """,Encoding.UTF8,"text/event-stream")});
        model.Replies.Enqueue(Text("Final response"));
        model.Replies.Enqueue(Text("""{"decision":"complete","note":"Checked","evidence":"Final response"}"""));
        await agent.Chat(payload,lifetime.Token);
        var messages=model.Requests[1].Get("messages").Rows().ToArray();
        Check(events.SequenceEqual(new[]{"think","start"," end","sent a","sent b","Final response","round 3"})&&
            messages[^3].S("content")=="start end"&&messages[^2].S("content").Contains("extra context")&&
            messages[^1].S("role")=="user"&&messages[^1].S("content")=="constraint two",
            "steering waits for the entire stream and delivers messages and attachments FIFO within one goal round");
        Check(model.Requests.Count==3&&model.Requests[^1].Get("messages").Rows().Last().S("content").Contains("constraint two")&&
            !input.Add(Update("c","late")),"steering reaches goal review and late input stays queued");

        var plain=JsonSerializer.SerializeToElement(new{chatId=id,model="test",messages=new[]{new{role="user",text="check"}}});
        foreach(bool ask in new[]{false,true}){
            store.Change(s=>s.SetAccess(id,ask?"ask":"full"));
            var consent=new Consent();
            input=new TurnInput(id,"turn1");
            events.Clear();
            agent=new Agent(new Strata(client),store,consent,(kind,value)=>{
                if(kind=="tool"&&value is Step step){
                    events.Add(step.State);
                    if(step.State==(ask?"asking":"running"))input.Add(Update("c","new instruction"));
                    if(step.State=="asking")Check(consent.Reply(step.Token!,"once"),"steering never answers an approval prompt");
                }
                if(kind=="steered")events.Add("sent");
            }){Input=input};
            model.Replies.Enqueue(Calculations(41,2));
            model.Replies.Enqueue(Text("OK"));
            await agent.Chat(plain,lifetime.Token);
            var followup=model.Requests[^1].Get("messages").Rows().ToArray();
            Check(events.Contains("done")&&!events.Contains("stopped")&&events.Last()=="sent"&&events.Count(e=>e=="running")==1&&
                followup.Any(m=>m.S("role")=="tool"&&m.S("content")=="42")&&followup[^1].S("content")=="new instruction",
                "steering preserves the active tool and reconsiders unstarted actions, approval="+ask);
        }
    }
    public static async Task Verify(string root){
        string id=Guid.NewGuid().ToString(),text="列出两项结果 "+Guid.NewGuid().ToString("N");
        var store=new Store(Path.Combine(root,"Goals"));
        var messages=new[]{new{role="user",text="please continue"}};
        var saved=new{state="saved",text,rounds=0};
        store.Save(JsonSerializer.SerializeToElement(new{id,title="test",goal=saved,messages}));
        Check(new Store(store.Root).Read(id).Get("goal").S("text")==text&&
            !Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(store.Root,"Chats",id+".json"))).Contains(text),"goal is private and survives chat reload");
        var model=new Model();
        using var client=new HttpClient(model){BaseAddress=new Uri("http://localhost/")};
        var events=new List<string>();
        var contexts=new List<JsonElement>();
        var rounds=new List<long>();
        var agent=new Agent(new Strata(client),store,new Consent(),(kind,value)=>{
            events.Add(kind);
            if(kind=="context")contexts.Add(JsonSerializer.SerializeToElement(value,Store.Json));
            if(kind=="goalRoundCompleted")rounds.Add((long)value);
        });
        async Task<JsonElement> Run(string state="running",string note="",int rounds=0){
            var payload=JsonSerializer.SerializeToElement(new{chatId=id,model="test",goal=new{state,text,note,rounds},messages});
            return JsonSerializer.SerializeToElement(await agent.Chat(payload,CancellationToken.None),Store.Json);
        }
        string SystemText(int index)=>model.Requests[index].Get("messages")[0].S("content");
        model.Replies.Enqueue(Text("Only one response"));
        await Run("saved");
        Check(model.Requests.Count==1&&SystemText(0).Contains(text)&&rounds.Count==0,"a saved goal adds context without spending a round");
        Check(events[0]=="context"&&contexts[0].N("input")==100&&contexts[0].N("output")==0&&contexts[0].N("used")==100
            &&contexts[^1].N("input")==90&&contexts[^1].N("output")==10,"prompt count arrives before the first delta and is replaced by reported usage");
        model.Replies.Enqueue(Text("Step one"));
        model.Replies.Enqueue(Text("""{"decision":"continue","note":"Step two remains"}"""));
        var first=await Run();
        Check(first.Get("review").S("decision")=="continue"&&first.N("total")==200&&events.Count(s=>s=="reviewing")==2,
            "normal reply stop is reviewed separately and usage counts both calls");
        Check(rounds.SequenceEqual(new long[]{1})&&first.N("completedRound")==1&&events.IndexOf("goalRoundCompleted")<events.IndexOf("reviewing"),
            "a final answer advances the meter before the verifier starts");
        Check(SystemText(1).Contains(text)&&!model.Requests[2].TryGetProperty("tools",out _),"goal verification has no tools");
        Check(contexts.Count==4&&events.LastIndexOf("context")<events.IndexOf("reviewing"),"goal verification does not overwrite the live window");
        model.Replies.Enqueue(Text("Both items delivered"));
        model.Replies.Enqueue(Text("""{"decision":"complete","note":"Both listed","evidence":"items delivered"}"""));
        var next=await Run("running","Step two remains",1);
        Check(SystemText(3).Contains("Step two remains")&&SystemText(3).Contains("\"round\":2")&&next.Get("review").S("decision")=="complete","progress carried to next round, exact evidence permits completion");
        model.Replies.Enqueue(Text("Partial","length"));
        var partial=await Run();
        Check(partial.Get("review").S("decision")=="continue"&&model.Requests.Count==6&&partial.N("completedRound")==0&&rounds.SequenceEqual(new long[]{1,2}),
            "truncation resumes the same round without charging it");
        model.Replies.Enqueue(Text("A plan"));
        model.Replies.Enqueue(Text("""{"decision":"complete","note":"ok","evidence":"not in output"}"""));
        model.Replies.Enqueue(Text("done"));
        Check((await Run()).Get("review").S("decision")=="blocked","missing evidence or invalid verification pauses without declaring completion");
        model.Replies.Enqueue(Text("Retain this answer"));
        model.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable){Content=JsonContent.Create(new{error=new{message="temporarily unavailable"}})});
        Check((await Run()).Get("review").S("decision")=="blocked","an unavailable verifier keeps the answer and pauses the goal");
        model.Replies.Enqueue(Text("Need input"));
        model.Replies.Enqueue(Text("""{"decision":"ask","note":"Choose format","question":"Which format?","options":["A","B","A"]}"""));
        var question=(await Run()).Get("question");
        Check(question.Get("multiple").ValueKind==JsonValueKind.False&&question.S("prompt")=="Which format?"&&question.Get("options").GetArrayLength()==2,"review asks a structured question without duplicating choices");
        model.Replies.Enqueue(Reply(new{choices=new[]{new{finish_reason="tool_calls",message=new{
            tool_calls=new[]{new{id="ask",type="function",function=new{name="ask_user",arguments="""{"question":"Which file?","options":["README","LICENSE"],"multiple":true}"""}}}
        }}}}));
        var ask=await Run("paused");
        Check(ask.Get("question").Get("multiple").ValueKind==JsonValueKind.True&&ask.Get("question").S("prompt")=="Which file?"&&!SystemText(model.Requests.Count-1).Contains(text)&&
            !ask.TryGetProperty("review",out _),"plain chats support questions without leaking a paused goal or executing another request");
        rounds.Clear();events.Clear();
        // Reproduce an ordinary chat that used to abort midway through batch 3.
        var plain=JsonSerializer.SerializeToElement(new{chatId=id,model="test",messages});
        contexts.Clear();
        model.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""
            data: {"choices":[{"delta":{"reasoning_content":"检查"}}]}
            data: {"choices":[{"delta":{"content":"OK"},"finish_reason":"stop"}]}
            data: {"choices":[],"usage":{"prompt_tokens":101,"completion_tokens":7,"total_tokens":108,"prompt_tokens_details":{"cached_tokens":40}}}
            data: [DONE]
            """,Encoding.UTF8,"text/event-stream")});
        var streamed=JsonSerializer.SerializeToElement(await agent.Chat(plain,CancellationToken.None),Store.Json);
        Check(contexts.Count>=3&&contexts[1].N("output")>0&&contexts[1].Get("estimated").ValueKind==JsonValueKind.True&&
            contexts[^1].N("used")==108&&contexts[^1].N("cached")==40&&contexts[^1].Get("estimated").ValueKind==JsonValueKind.False&&
            streamed.Get("context").GetRawText()==contexts[^1].GetRawText(),"reasoning updates the active window before final streamed usage including cache");
        contexts.Clear();
        int from=model.Requests.Count,offset=1;
        foreach(var size in new[]{4,4,3,1,1,1,1,65}){
            model.Replies.Enqueue(Calculations(offset,size));
            offset+=size;
        }
        model.Replies.Enqueue(Text("Done with ordinary chat"));
        var ordinary=JsonSerializer.SerializeToElement(await agent.Chat(plain,CancellationToken.None),Store.Json);
        var seen=model.Requests[^1].Get("messages").Rows().Where(m=>m.S("role")=="tool").ToArray();
        Check(model.Requests.Count==from+9&&model.Requests.Skip(from).All(r=>r.Get("tools").GetArrayLength()>0)&&
            seen.Length==80&&seen.Select(m=>m.S("content")).SequenceEqual(Enumerable.Range(2,80).Select(i=>i.ToString())),
            "ordinary chat finishes 4+4+3 and eight batches including 65 calls in one response, with all results in order");
        Check(rounds.Count==0&&!events.Contains("reviewing")&&!ordinary.TryGetProperty("review",out _)&&
            ordinary.N("completedRound")==0&&ordinary.S("finish")=="stop","ordinary tools never start or spend goal rounds");
        Check(contexts.Count(c=>c.N("input")==100&&c.N("output")==0)==9&&contexts[^1].N("used")==100&&ordinary.N("total")>100,
            "each tool follow-up starts a fresh count, independent of total turn cost");
        model.Replies.Enqueue(Reply(new{choices=new[]{new{finish_reason="tool_calls",message=new{
            content="",tool_calls=new[]{new{id="analyze",type="function",function=new{name="task",arguments="""{"prompts":["Summarize A","Summarize B"]}"""}}}
        }}}}));
        model.Replies.Enqueue(Text("alpha"));
        model.Replies.Enqueue(Text("beta"));
        model.Replies.Enqueue(Text("done"));
        var isolated=JsonSerializer.SerializeToElement(await agent.Chat(plain,CancellationToken.None),Store.Json);
        var result=model.Requests[^1].Get("messages").Rows().Last().S("content");
        Check(!model.Requests[^2].TryGetProperty("tools",out _)&&!model.Requests[^3].TryGetProperty("tools",out _)&&
            result.Contains("alpha")&&result.Contains("beta")&&isolated.N("total")>=300&&isolated.N("completedRound")==0,
            "independent analyses return results, count usage, and never receive tools or spend goal rounds");
        model.Replies.Enqueue(Reply(new{choices=new[]{new{finish_reason="tool_calls",message=new{
            content="",tool_calls=new[]{new{id="work",type="function",function=new{name="task",arguments="""{"prompts":["compute"],"use_tools":true}"""}}}
        }}}}));
        model.Replies.Enqueue(Calculations(41,1));
        model.Replies.Enqueue(Text("checked 42"));
        model.Replies.Enqueue(Text("finished"));
        await agent.Chat(plain,CancellationToken.None);
        Check(model.Requests[^2].Get("messages").Rows().Last().S("content")=="42"&&
              model.Requests[^1].Get("messages").Rows().Last().S("content").Contains("checked 42")&&
              !model.Requests[^3].Get("tools").Rows().Any(t=>t.Get("function").S("name")=="task"),"worker executes its own approved tool loop without recursive delegation");
        events.Clear();
        store.Change(s=>s.ComputerUse=true);
        model.Replies.Enqueue(Reply(new{choices=new[]{new{finish_reason="length",message=new{
            content="",tool_calls=new[]{new{id="desk",type="function",function=new{name="computer_window",arguments="""{"action":"list"}"""}}}
        }}}}));
        bool truncated=false;
        try{await agent.Chat(plain,CancellationToken.None);}catch(InvalidOperationException){truncated=true;}
        Check(truncated&&!events.Contains("tool"),"a truncated model response never starts a desktop action");
        store.Change(s=>s.ComputerUse=false);
        events.Clear();
        model.Replies.Enqueue(Reply(new{choices=new[]{new{finish_reason="tool_calls",message=new{
            content="Before I proceed",tool_calls=new[]{new{id="ask",type="function",function=new{name="ask_user",arguments="""{"question":"Which file?"}"""}}}
        }}}}));
        var clarification=await Run();
        Check(clarification.Get("question").S("prompt")=="Which file?"&&rounds.Count==0&&clarification.N("completedRound")==0,
            "asking for input mid-stage does not complete a round");
        events.Clear();
        int start=model.Requests.Count;
        model.Replies.Enqueue(Calculations(1,3));
        model.Replies.Enqueue(Calculations(4,4));
        model.Replies.Enqueue(Calculations(8,5));
        for(int i=13;i<=17;i++)model.Replies.Enqueue(Calculations(i,1));
        model.Replies.Enqueue(Calculations(18,12));
        model.Replies.Enqueue(Text("All checks finished"));
        model.Replies.Enqueue(Text("""{"decision":"complete","note":"Confirmed","evidence":"checks finished"}"""));
        var many=await Run(rounds:2);
        var final=model.Requests[^2];
        Check(model.Requests.Count==start+11&&final.Get("messages").Rows().Count(m=>m.S("role")=="tool")==29&&
            final.Get("tools").GetArrayLength()>0&&many.Get("review").S("decision")=="complete",
            "nine batches, including 3+4+5 and a batch of twelve, reach a normal answer with every tool result");
        Check(rounds.SequenceEqual(new long[]{3})&&many.N("completedRound")==3&&
            events.LastIndexOf("tool")<events.IndexOf("goalRoundCompleted")&&events.IndexOf("goalRoundCompleted")<events.IndexOf("reviewing"),
            "all tool batches and the review share a single completed stage");
        rounds.Clear();
        model.Replies.Enqueue(Calculations(1,2));
        model.Replies.Enqueue(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable){Content=JsonContent.Create(new{error=new{message="offline"}})});
        bool failed=false;
        try{await Run();}catch(Exception e)when(e is InvalidOperationException or HttpRequestException){failed=true;}
        Check(failed&&rounds.Count==0,"interrupted tool follow-up never advances the meter");
        model.Replies.Enqueue(Text("Cut short","content_filter"));
        var blocked=await Run();
        Check(blocked.Get("review").S("decision")=="blocked"&&rounds.Count==0,
            "a non-terminal partial answer cannot be credited as a finished stage");
        model.Replies.Enqueue(Text("Final paragraph"));
        model.Replies.Enqueue(Text("""{"decision":"continue","note":"Continue"}"""));
        using var stop=new CancellationTokenSource();
        var interrupted=new Agent(new Strata(client),store,new Consent(),(kind,value)=>{
            if(kind=="goalRoundCompleted")rounds.Add((long)value);
            if(kind=="reviewing"&&value is true)stop.Cancel();
        });
        bool cancelled=false;
        try{await interrupted.Chat(JsonSerializer.SerializeToElement(new{chatId=id,model="test",goal=new{state="running",text,rounds=4},messages}),stop.Token);}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled&&rounds.SequenceEqual(new long[]{5})&&model.Replies.Count==1,
            "cancelling a progress check retains exactly one finished reply");
        model.Replies.Dequeue().Dispose();
        Check(model.Replies.Count==0,"goal fixture consumed exactly the expected requests");
        store.Change(s=>s.SetAccess(id,"full"));
        await VerifyCompression(store,id);
        await VerifySteering(store,id);
    }
}
