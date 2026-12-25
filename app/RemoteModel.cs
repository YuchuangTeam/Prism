using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Prism;

internal sealed class UnsupportedToolsException():InvalidOperationException(T("当前服务不支持工具调用。","This service does not support tool calls."));

internal static class Reasoning {
    // Distinct levels accepted by Control's serve/frontend.py and family dialects.
    // The default is always implicit. Unknown families receive no override.
    public static string[] Local(JsonElement model){
        var family=model.S("family");
        if(family==""){
            string name=model.S("model_name").ToLowerInvariant();
            family=name switch{
                _ when name.StartsWith("qwen4-35b-")=>"qwen4-35b-a3b",
                _ when name.StartsWith("glimmer-")=>"glimmer",
                _ when name.StartsWith("nemochonk-")=>"nemochonk",
                _ when name.StartsWith("deepseek-v4.1-")=>"deepseek41",
                _ when name.StartsWith("qwen3.8-flash-next-")=>"qwen",
                _=>""
            };
        }
        return family switch{
            "glimmer"=>["low","medium","high","xhigh"],
            "qwen4-35b-a3b"=>["off","low","high","xhigh"],
            "deepseek41"=>["off","low","medium","high","max"],
            "nemochonk"=>["off","low","high","max"],
            "ling-3.2-air"=>["off","on"],
            "hy4-flash"=>["off","high","max"],
            "inkling-2-mini"=>["off","minimal","low","medium","high","max"],
            "qwen" or "swift" or "coder" or "unsloth" or "gyro" or "nvfp4" or "qwen36" or "ornith"=>["off","low","medium","high"],
            _=>[]
        };
    }

    public static void Apply(Dictionary<string,object> body,string effort,string[] allowed,RemoteModel? remote){
        if(!allowed.Contains(effort))return;
        var word=effort switch{"off"=>"none","on"=>"high",_=>effort};
        switch(remote?.Mode){
            case "toggle":
                body["chat_template_kwargs"]=new{enable_thinking=effort=="on"};
                break;
            case "deepseek":
                body["thinking"]=new{type=effort=="off"?"disabled":"enabled"};
                if(effort!="off")body["reasoning_effort"]=word;
                break;
            case "effort" when remote.Protocol=="responses":
                body["reasoning"]=new{effort=word};
                break;
            case "effort" when remote.Protocol=="messages":
                body["thinking"]=new{type=effort=="off"?"disabled":"adaptive"};
                if(effort!="off")body["output_config"]=new{effort=word};
                break;
            case "effort":case null:
                body["reasoning_effort"]=word;
                break;
        }
    }
}

internal sealed record RemoteModel(string Id,string BaseUrl,string Protocol,string ModelId,int Context,int MaxOutput,
    bool Tools,bool Vision,string Mode,string[] Efforts,string? DisplayName=null,int[]? Contexts=null,int DefaultContext=0){
    static readonly HttpClient Client=new(new SocketsHttpHandler{
        AllowAutoRedirect=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(15),PooledConnectionLifetime=TimeSpan.FromMinutes(5)
    }){Timeout=Timeout.InfiniteTimeSpan};

    public static RemoteModel Find(Settings settings,string id)=>settings.Remotes.Find(m=>m.Id==id)
        ??throw new InvalidOperationException(T("找不到这项自定义配置，请重新选择模型。","Custom configuration missing. Select the model again."));
    public static void Delete(Settings settings,string id){
        settings.Remotes.Remove(Find(settings,id));
        settings.Keys.Remove(id);
    }
    public long Window(long requested){
        var limit=requested>0?requested:DefaultContext>0?DefaultContext:Context;
        if(Contexts is not {Length:>0})return Math.Min(limit,Context);
        return Contexts.LastOrDefault(n=>n<=limit,Contexts[0]);
    }
    static string Normalize(string value,string protocol){
        if(value.Length>2048||value.Any(char.IsControl)||!Uri.TryCreate(value.Trim(),UriKind.Absolute,out var url)
            ||url.Scheme is not ("https" or "http")||url.UserInfo!=""||url.Query!=""||url.Fragment!=""||url.Host=="")
            throw new ArgumentException(T("请填写有效的 HTTP 或 HTTPS 基础地址，不包含账号、查询参数或片段。","Enter an HTTP or HTTPS base URL without credentials, queries or fragments."));
        var path=url.AbsolutePath.TrimEnd('/');
        var suffix=Suffix(protocol);
        if(path.EndsWith(suffix,StringComparison.Ordinal))path=path[..^suffix.Length];
        else if(path==""||protocol=="messages"&&!path.EndsWith("/v1",StringComparison.Ordinal))path+="/v1";
        return url.GetLeftPart(UriPartial.Authority)+path;
    }
    static string Suffix(string protocol)=>protocol switch{
        "chat"=>"/chat/completions","responses"=>"/responses","messages"=>"/messages",
        _=>throw new ArgumentException(T("未知的接口类型。","Unknown API type."))
    };
    public static void Save(Settings s,JsonElement data){
        var id=data.S("id");
        var old=id==""?null:Find(s,id);
        var protocol=data.S("protocol");
        var url=Normalize(data.S("baseUrl"),protocol);
        string key=data.S("apiKey").Trim();
        bool clear=data.Get("clearKey").ValueKind==JsonValueKind.True;
        if(old!=null&&s.Keys.ContainsKey(id)&&key==""&&!clear&&(url!=old.BaseUrl||old.Protocol!=protocol))
            throw new ArgumentException(T("更换地址或协议后请重新输入密钥，或选择清除原密钥。","Re-enter or clear the key after changing the address or protocol."));
        var rows=data.Get("models").Rows().ToArray();
        if(rows.Length is <1 or >32||old!=null&&rows.Length!=1)throw new ArgumentException(T("每次可添加 1 至 32 个模型，编辑时仅限一个。","Add 1 to 32 models or edit one model at a time."));
        int index=0;
        foreach(var row in rows){
            ++index;var prefix=T($"第 {index} 个模型，",$"Model {index} · ");
            var name=row.S("modelId").Trim();
            var display=row.S("displayName").Trim();
            if(name.Length is 0 or >256||name.Any(char.IsControl))throw new ArgumentException(prefix+T("请填写有效的模型 ID。","Enter a valid model ID."));
            if(display.Length>256||display.Any(char.IsControl))throw new ArgumentException(prefix+T("请检查显示名称。","Check the display name."));
            if(s.Remotes.Any(m=>m.Id!=id&&m.Protocol==protocol&&m.BaseUrl==url&&m.ModelId==name))
                throw new ArgumentException(prefix+T("此地址下已添加相同的模型 ID。","This endpoint already has a model with that ID."));
            var context=row.N("context");
            var output=row.N("maxOutput");
            int[]? windows=null;
            var initial=row.N("defaultContext");
            if(row.Get("contexts") is {ValueKind:JsonValueKind.Array} sizes){
                var values=new SortedSet<int>();
                foreach(var size in sizes.EnumerateArray()){
                    if(size.ValueKind!=JsonValueKind.Number||!size.TryGetInt32(out var n)||n is <1 or >100000000||!values.Add(n))
                        throw new ArgumentException(prefix+T("请检查支持的上下文窗口。","Check the supported context windows."));
                }
                if(values.Count>0){
                    windows=values.ToArray();
                    context=windows[^1];
                }else context=0;
            }
            if(initial<0||initial>context||initial>0&&windows?.Contains((int)initial)!=true)
                throw new ArgumentException(prefix+T("默认上下文必须是支持的档位。","The default context must be one of the supported sizes."));
            if(context is <0 or >100000000||output is <0 or >10000000||context>0&&output>context)
                throw new ArgumentException(prefix+T("请检查上下文和最大输出长度，输出不能超过上下文。","Check context and output size. Maximum output cannot exceed context."));
            var mode=row.S("mode");
            string[] choices=mode switch{
                "default"=>[],
                "toggle" when protocol=="chat"=>["off","on"],
                "deepseek" when protocol=="chat"=>["off","low","high","max"],
                "effort" when protocol=="messages"=>["off","low","medium","high","xhigh","max"],
                "effort"=>["off","minimal","low","medium","high","xhigh","max"],
                _=>throw new ArgumentException(T("该接口不支持此思考配置。","This API does not support the selected reasoning mode."))
            };
            var levels=mode=="effort"?choices.Where(k=>row.Get("efforts").Rows().Any(v=>v.GetString()==k)).ToArray():choices;
            if(mode=="effort"&&levels.Length==0)throw new ArgumentException(prefix+T("请选择模型支持的思考档位。","Select supported reasoning levels."));
            // New models follow the chat's tool permissions. Keep prior opt-outs when editing a legacy model.
            var model=new RemoteModel(old?.Id??("remote:"+Guid.NewGuid().ToString("N")),url,protocol,name,(int)context,(int)output,
                old?.Tools??true,row.Get("vision").ValueKind==JsonValueKind.True,mode,levels,
                display==""?null:display,windows,(int)initial);
            if(old==null)s.Remotes.Add(model);else s.Remotes[s.Remotes.IndexOf(old)]=model;
            if(clear||key!="")s.SetSecret(model.Id,clear?"":key);
        }
    }
    internal static bool RejectsTools(string error){
        var text=error.ToLowerInvariant();
        return (text.Contains("tools")||text.Contains("tool_choice")||text.Contains("tool use")||text.Contains("tool calling")||text.Contains("工具调用"))
            &&(text.Contains("unsupported")||text.Contains("not support")||text.Contains("unknown parameter")||text.Contains("不支持"));
    }
    public async Task<HttpResponseMessage> Request(Settings settings,object body,CancellationToken ct){
        using var request=new HttpRequestMessage(HttpMethod.Post,BaseUrl+Suffix(Protocol)){Content=JsonContent.Create(body)};
        var key=settings.Secret(Id);
        if(Protocol=="messages"){
            request.Headers.Add("anthropic-version","2023-06-01");
            if(key!="")request.Headers.Add("x-api-key",key);
        }else if(key!="")request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        HttpResponseMessage response;
        try{response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);}
        catch(HttpRequestException){throw new IOException(T("连接自定义模型失败，请检查服务地址、网络和证书。","Could not connect to this model. Check the address, network and certificate."));}
        if(response.IsSuccessStatusCode)return response;
        using(response){
            if((int)response.StatusCode is 400 or 422 && body is Dictionary<string,object> fields && fields.ContainsKey("tools")){
                var stream=await response.Content.ReadAsStreamAsync(timeout.Token);
                var data=new byte[8192];
                var n=await stream.ReadAtLeastAsync(data,data.Length,false,timeout.Token);
                if(RejectsTools(System.Text.Encoding.UTF8.GetString(data,0,n)))throw new UnsupportedToolsException();
            }
            var why=(int)response.StatusCode switch{
                401 or 403=>T("请检查 API 密钥和模型权限。","Check your API key and model access."),404=>T("请检查基础地址、接口类型和模型 ID。","Check the base URL, API type and model ID."),
                429=>T("请求太频繁或额度不足。","Rate limit or quota exceeded."),>=300 and <400=>T("请直接填写最终服务地址，Prism 不会转发密钥。","Enter the final service URL. Prism does not forward keys to redirects."),
                400 or 422=>T("请检查模型 ID、工具、思考档位和输出上限。","Check the model ID, tools, reasoning effort and output limit."),_=>T("请检查服务是否可用。","Check service availability.")
            };
            throw new InvalidOperationException(T($"自定义接口返回 HTTP {(int)response.StatusCode}。{why}",$"Custom API returned HTTP {(int)response.StatusCode}. {why}"));
        }
    }
    public static async Task Test(Settings settings,string id){
        var model=Find(settings,id);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var body=ModelProtocol.Request(model,model.ModelId,[new {role="user",content="Reply with OK."}],[],64);
        using var response=await model.Request(settings,body,timeout.Token);
        var result=await ModelProtocol.Read(response,model.Protocol,(_,_)=>{},timeout.Token);
        if(result.Body.Length==0&&result.Reasoning.Length==0&&result.Generated==0)throw new InvalidDataException(T("接口没有返回可识别的模型输出。","No recognizable response received."));
    }
}
