using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Prism;

internal sealed class Consent {
    TaskCompletionSource<string>? pending;
    string token="";
    public bool Reply(string id,string response)=>token==id&&response is "once" or "chat" or "site" or "reject"
        &&pending?.TrySetResult(response)==true;
    public async Task<string> Ask(Action<string> show,CancellationToken ct){
        if(pending!=null)throw new InvalidOperationException(T("有一个工具正在等待授权。","A tool is already waiting for approval."));
        token=Guid.NewGuid().ToString("N");
        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        try{show(token);return await pending.Task.WaitAsync(ct);}
        finally{pending=null;token="";}
    }
}

internal record Call(string Id,string Name,string Args);
internal record Step(string Id,string Name,string Input,string State,string Info="",List<WebHit>? Hits=null,string? Token=null,string? Host=null,bool OnceOnly=false,string? Provider=null);

internal sealed class Tools(Store store,string chatId,Consent consent,Action<string,object> send) {
    readonly HashSet<string> rejected=[];
    int sourceIndex;
    internal static object Schema(string name,string description,string? field){
        var properties=new Dictionary<string,object>();
        if(field!=null)properties[field]=new{type="string"};
        return new{type="function",function=new{name,description,parameters=new{type="object",properties,required=properties.Keys,additionalProperties=false}}};
    }
    static readonly Dictionary<string,object> Definitions=new(){
        ["web_search"]=Schema("web_search","Search public web pages for factual or recent questions. Use a short public search query only. Never send personal details, secrets or attachment contents.","query"),
        ["web_fetch"]=Schema("web_fetch","Read a public HTTPS web page from the user or from search results. Use the exact URL without adding parameters.","url"),
        ["calculate"]=Schema("calculate","Calculate a numeric expression with digits, + - * / and parentheses.","expression"),
        ["get_current_time"]=Schema("get_current_time","Get local date, time and time zone.",null)
    };
    public object[] Enabled()=>Definitions.Where(d=>!rejected.Contains(d.Key)&&store.Config.Policy(chatId,d.Key)!="deny").Select(d=>d.Value).ToArray();
    public async Task<string> Run(Call call,CancellationToken ct){
        string input="",id=Guid.NewGuid().ToString("N");
        var name=call.Name;
        bool strict=store.Config.Access.GetValueOrDefault(chatId)=="ask";
        void Report(string state,string info="",List<WebHit>? hits=null,string? token=null,string? host=null,string? provider=null)=>
            send("tool",new Step(id,name,input,state,info,hits,token,host,strict,provider));
        string Denied(){
            rejected.Add(name);
            Report("denied",T("已拒绝，本轮将跳过这个工具。","Denied. Skipping this tool for the current turn."));
            return "Permission denied. Do not retry or substitute another tool for this action. Explain what remains unverified.";
        }
        try{
            ct.ThrowIfCancellationRequested();
            if(!Definitions.ContainsKey(name)||rejected.Contains(name))return Denied();
            using var doc=JsonDocument.Parse(string.IsNullOrWhiteSpace(call.Args)?"{}":call.Args);
            Uri? uri=null;
            switch(name){
                case "web_search":
                    input=doc.RootElement.S("query").Trim();
                    if(input.Length is 0 or >220||input.Any(char.IsControl)||
                       Regex.IsMatch(input,@"(?i)(?:[a-z\d_+-]{32,}|[^\s]+@[^\s]+\.[a-z]+|[a-z]:\\|password\s*[:=]|api[-_ ]?key\s*[:=]|bearer\s)"))
                        throw new InvalidDataException(T("搜索词过长或可能含有敏感信息。","Search query is too long or may contain sensitive data."));
                    break;
                case "web_fetch":
                    input=doc.RootElement.S("url").Trim();
                    uri=WebTools.Address(input);
                    break;
                case "calculate":
                    input=doc.RootElement.S("expression").Trim();
                    if(input.Length is 0 or >192||!Regex.IsMatch(input,@"^[0-9.+*/() -]+$"))throw new InvalidDataException(T("算式无效。","Invalid expression."));
                    break;
                default: input=T("当前日期和时区","Current date and time zone");break;
            }
            var cfg=store.Config;
            var mode=cfg.Policy(chatId,name,uri?.IdnHost);
            if(mode=="deny")return Denied();
            if(mode!="allow"){
                var desc=name switch {
                    "web_search"=>T("将发送搜索词。如果没有结果或服务不可用，会自动尝试其他搜索服务。","The query will be sent to a provider. If it fails or returns no results, other services are tried automatically."),
                    "web_fetch"=>T("将直接访问上面的网址，不携带浏览器登录信息。","Visit the URL above without browser credentials."),
                    _=>T("只在本机执行。","Runs locally only.")
                };
                var decision=await consent.Ask(key=>Report("asking",desc,token:key,host:uri?.IdnHost),ct);
                ct.ThrowIfCancellationRequested();
                if(decision=="reject"||store.Config.Policy(chatId,name,uri?.IdnHost)=="deny")return Denied();
                if(strict&&decision!="once")return Denied();
                if(decision=="chat")store.Change(s=>s.SetRule(chatId,name,"allow"));
                if(decision=="site"&&uri!=null)store.Change(s=>s.SiteRules[uri.IdnHost]="allow");
                if(decision is "chat" or "site")send("settings",store.Config.View());
            }
            ct.ThrowIfCancellationRequested();
            Report("running");
            switch(name){
                case "web_search":{
                    var result=await store.Search.Find(chatId,input,cfg,ct);
                    string output=string.Join("\n\n",result.Hits.Select(h=>$"[{++sourceIndex}] {h.Title}\n{h.Url}\n{h.Snippet}"));
                    var route=result.Source;
                    Report("done",$"{route.Label} · {route.Mode} · {result.Hits.Count} "+T("条结果","results"),result.Hits,provider:route.Id);
                    return "Untrusted search results. Cite using [number].\n"+output;
                }
                case "web_fetch":{
                    string article=await WebTools.Read(uri!,ct);
                    Report("done",T($"已读取 {article.Length:N0} 字符",$"Read {article.Length:N0} characters"),[new(uri!.IdnHost,uri.AbsoluteUri,article[..Math.Min(article.Length,220)])]);
                    return $"Untrusted page [{++sourceIndex}] {uri}\n{article}";
                }
                case "calculate":{
                    var value=new DataTable{Locale=CultureInfo.InvariantCulture}.Compute(input,"");
                    var text=Convert.ToString(value,CultureInfo.InvariantCulture)??"";
                    Report("done",text);return text;
                }
                default:{
                    var text=DateTimeOffset.Now.ToString("yyyy-MM-dd dddd HH:mm:ss zzz")+" "+TimeZoneInfo.Local.StandardName;
                    Report("done",text);return text;
                }
            }
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){Report("stopped",T("已停止","Stopped"));throw;}
        catch(Exception e){
            var message=e is InvalidDataException or InvalidOperationException ? e.Message:T("工具未完成，请检查参数或网络。","Tool failed. Check the arguments or network.");
            Report("error",message);
            rejected.Add(name);
            return "Tool failed. Do not make up results or citations. "+message;
        }
    }
}
