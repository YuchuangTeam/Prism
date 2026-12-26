using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Prism;

internal sealed class Strata(HttpClient http) {
    public static HttpClient LocalClient()=>new(new SocketsHttpHandler {
        UseProxy=false,AllowAutoRedirect=false,UseCookies=false,ConnectTimeout=TimeSpan.FromSeconds(4)
    }){Timeout=Timeout.InfiniteTimeSpan};

    public async Task<HttpResponseMessage> Request(string path,object? body,CancellationToken ct){
        using var message=new HttpRequestMessage(body==null?HttpMethod.Get:HttpMethod.Post,
            path);
        if(body!=null)message.Content=JsonContent.Create(body);
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(10));
        var response=await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,limit.Token);
        if(response.IsSuccessStatusCode)return response;
        using(response){
            if((int)response.StatusCode==401)throw new InvalidOperationException(T("后端鉴权失败，请重启 Prism。","Backend authentication failed. Restart Prism."));
            string detail="";
            try {
                var obj=await response.Content.ReadFromJsonAsync<JsonElement>(limit.Token);
                detail=obj.Get("error").S("message");
                if(detail=="")detail=obj.S("error");
                if(detail=="")detail=obj.S("message");
            }catch(JsonException){}
            throw new InvalidOperationException(T($"Strata 返回 {(int)response.StatusCode}。",$"Strata returned {(int)response.StatusCode}. ")+detail[..Math.Min(360,detail.Length)]);
        }
    }
    async Task<JsonElement> Json(string path,object? body,CancellationToken ct,int seconds=12){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        using var response=await Request(path,body,timeout.Token);
        return await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
    }
    public Task<JsonElement> Native(CancellationToken ct,bool force=false)=>Json(force?"api/native?refresh=1":"api/native",null,ct,75);
    public Task<JsonElement> Monitor(CancellationToken ct)=>Json("api/monitor",null,ct,25);
    public Task SetServiceKeys(string[] digests)=>Json("api/service/keys",new{digests},CancellationToken.None,6);
    public Task<JsonElement> Count(object body,CancellationToken ct)=>Json("api/prompt-count",body,ct,95);
    public static object Status(JsonElement s){
        if(s.Get("installed").Get("models").ValueKind!=JsonValueKind.Array&&s.Get("instances").ValueKind!=JsonValueKind.Array)
            throw new InvalidDataException(T("未检测到 Prism 的模型管理接口。","Prism model management API not found."));
        return new {
            engine=s.S("engine"),control=s.S("control"),controlRestart=s.Get("controlRestart").ValueKind==JsonValueKind.True,
            folder=s.S("folder"),catalog=s.Get("catalog"),hardware=s.Get("hardware") is {ValueKind:JsonValueKind.Object} hw?hw:(JsonElement?)null,
            service=s.Get("service"),error=s.S("error"),checking=s.Get("checking"),
            models=s.Get("installed").Get("models").Rows().Select(m=>new{
                id=m.S("model"),name=m.S("model_name"),ready=m.Get("ready").ValueKind==JsonValueKind.True,
                sharedBytes=m.N("sharedBytes"),removableGb=m.Get("removableGb") is {ValueKind:JsonValueKind.Number} gb?gb.GetDouble():(double?)null,
                alias=m.Get("custom").ValueKind==JsonValueKind.True,efforts=Reasoning.Local(m),tuning=m.Get("tuning") is {ValueKind:JsonValueKind.Object} fields?fields:(JsonElement?)null,
                draft=m.Get("draft") is {ValueKind:JsonValueKind.Object} draft?new{name=draft.S("name"),bytes=draft.N("bytes"),enabled=draft.Get("enabled").ValueKind==JsonValueKind.True,ready=draft.Get("ready").ValueKind==JsonValueKind.True}:null,
                context=m.N("context"),contexts=m.Get("contexts").Rows().ToArray(),gb=m.Get("diskGb").ValueKind==JsonValueKind.Number?m.Get("diskGb").GetDouble():0
            }).ToArray(),
            instances=s.Get("instances").Rows().Select(m=>new{
                id=m.S("id"),model=m.S("model"),api=m.S("apiModelId"),status=m.S("status"),context=m.N("context"),
                vision=m.Get("vision").ValueKind==JsonValueKind.True, error=m.S("error")
            }).ToArray(),
            jobs=s.Get("jobs").Rows().Select(j=>new{
                id=j.S("id"),kind=j.S("kind"),state=j.S("state"),model=j.S("model"),error=j.S("error"),summary=j.S("summary"),skippedDraft=j.S("skippedDraft"),
                updates=j.Get("updates") is {ValueKind:JsonValueKind.Array} updates?updates:(JsonElement?)null
            }).ToArray()
        };
    }
    public Task<JsonElement> Manage(string method,JsonElement p,CancellationToken ct)=>method switch {
        "updates"=>Json("api/updates",null,ct,170),
        "engines"=>Json("api/engines",null,ct,75),
        "useEngine" or "removeEngine"=>Json(method=="useEngine"?"api/engines/use":"api/engines/remove",
            new{family=p.S("family"),folder=p.S("folder"),version=p.S("version")},ct,600),
        "update"=>Json("api/update",new{},ct,30),
        "service"=>Json("api/service",new{port=p.N("port"),lan=p.Get("lan").ValueKind==JsonValueKind.True},ct),
        "install" or "installPlan"=>Json("api/native/operations",new{kind=method,args=new{
            family=p.S("family"),model=p.S("model"),id=p.S("id"),
            storage=p.Get("storage") is {ValueKind:JsonValueKind.Object} space?space:(JsonElement?)null}},ct,90),
        "removeModel"=>Json("api/native/operations",new{kind="remove",args=new{
            family=p.S("family"),model=p.S("id"),version=p.S("version"),expected=p.Get("expected"),
            sharedBytes=p.N("sharedBytes"),removableGb=p.Get("removableGb") is {ValueKind:JsonValueKind.Number} gb?gb.GetDouble():(double?)null,
            confirmed=p.Get("confirmed").ValueKind==JsonValueKind.True}},ct,90),
        "cancelJob"=>Json("api/cancel",new{id=p.S("id")},ct,60),
        _=>throw new ArgumentException(T("无效的操作。","Invalid action."))
    };
    public Task<JsonElement> Directory(string path)=>Json("api/directory",new{path},CancellationToken.None,30);
    public async Task<object> Operate(string operation,string id,string[] expected,long context,CancellationToken ct,JsonElement tuning=default){
        var state=await Native(ct);
        var instances=state.Get("instances").Rows().ToArray();
        if(operation=="load"){
            if(!state.Get("installed").Get("models").Rows().Any(m=>m.S("model")==id&&m.Get("ready").ValueKind==JsonValueKind.True))
                throw new InvalidOperationException(T("模型尚未安装完整，请先完成下载。","Finish downloading the model first."));
            if(!expected.Order().SequenceEqual(instances.Select(i=>i.S("id")).Order()))
                throw new InvalidOperationException(T("运行中的模型已变化，请刷新后再次确认。","The running model has changed. Refresh and confirm again."));
            var job=await Json("api/native/operations",new{kind="load",args=new{model=id,context=context==0?(long?)null:context,tuning=tuning.ValueKind==JsonValueKind.Object?tuning:(JsonElement?)null}},ct,120);
            return new{id=job.S("id")};
        }
        if(operation!="unload"||!Guid.TryParseExact(id,"D",out _)||!instances.Any(i=>i.S("id")==id))throw new InvalidOperationException(T("找不到这个模型实例。","Model instance not found."));
        await Json($"api/native/instances/{id}/unload",new{},ct,90);
        return new{id=""};
    }
}
