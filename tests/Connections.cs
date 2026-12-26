using System.Net.Http;
using System.IO;
using System.Text.Json;
using Prism;

internal static class Connections {
    static void Check(bool value,string label){
        if(!value)throw new Exception(label);
        Console.WriteLine("OK "+label);
    }
    static JsonElement Data(object v)=>JsonSerializer.SerializeToElement(v);
    public static async Task Verify(Store main){
        var usage=new TurnUsage();
        usage.Add(new ModelProtocol.Completion((_,_)=>{}){Prompt=500,Generated=30,Cached=100,Total=530},new{});
        var last=usage.Add(new ModelProtocol.Completion((_,_)=>{}){Prompt=1218,Generated=798,Cached=1208},new{});
        Check(usage.Total==2546&&!usage.Estimated&&last.used==2016,"turn totals include every request, cached tokens counted once, context uses last request only");
        var missing=new ModelProtocol.Completion((_,_)=>{});
        missing.Body.Append("estimated reply");
        var estimate=usage.Add(missing,new{input="question"});
        Check(usage.Estimated&&estimate.estimated&&estimate.used>0&&usage.Total==2546+estimate.used,"missing request usage is marked as estimated");
        var store=new Store(Path.Combine(main.Root,"Connections"));
        var key=Guid.NewGuid().ToString();
        var first=new{modelId="alpha",displayName="测试模型",contexts=new[]{65536,16384,32768},defaultContext=32768,maxOutput=4096,mode="effort",efforts=new[]{"medium","high"}};
        var second=new{modelId="beta",context=32768,maxOutput=4096,mode="default"};
        const string url="https://example.test/v1/responses";
        store.Change(c=>RemoteModel.Save(c,Data(new{protocol="responses",apiKey=key,baseUrl=url,models=new object[]{first,second}})));
        var config=new Store(store.Root).Config;
        Check(config.Remotes.Count==2&&config.Remotes.All(m=>m.BaseUrl=="https://example.test/v1"&&config.Secret(m.Id)==key)
            &&!File.ReadAllText(Path.Combine(store.Root,"settings.json")).Contains(key)&&!JsonSerializer.Serialize(config.View()).Contains(key),"batch add, DPAPI and private key handling");
        var r=config.Remotes.First();
        Check(config.Remotes.All(m=>m.Tools),"new connectors follow chat tool permissions without per-model toggles");
        Check(RemoteModel.RejectsTools("Model does not support tools")&&!RemoteModel.RejectsTools("Unsupported model ID")
            &&!RemoteModel.RejectsTools("Invalid schema in tools"),"only retry explicit tool incompatibility");
        Check(r.DisplayName=="测试模型"&&r.ModelId=="alpha"&&r.Context==65536&&r.Window(0)==32768&&r.Window(48000)==32768&&r.Window(70000)==65536&&r.Window(4096)==16384
            &&config.Remotes[1].Window(0)==32768&&config.Remotes[1].Window(27000)==27000,"per-ID default, supported windows, display name and legacy size");
        var invalid=new{modelId="delta",mode="default",contexts=new[]{16384,65536},defaultContext=32768};
        try{
            store.Change(c=>RemoteModel.Save(c,Data(new{protocol="responses",baseUrl=url,models=new object[]{new{modelId="gamma",mode="default"},invalid}})));
            throw new Exception("invalid window accepted");
        }catch(ArgumentException){}
        Check(new Store(store.Root).Config.Remotes.Count==2,"invalid second model rolls back whole batch");
        store.Change(c=>RemoteModel.Save(c,Data(new{id=r.Id,protocol="responses",baseUrl=url,models=new[]{first}})));
        Check(store.Config.Secret(r.Id)==key,"blank edit keeps encrypted key");
        try{
            store.Change(c=>RemoteModel.Save(c,Data(new{id=r.Id,protocol="responses",baseUrl="https://other.test",models=new[]{first}})));
            throw new Exception("accepted key reuse on another service");
        }catch(ArgumentException){}
        var body=new Dictionary<string,object>();
        Reasoning.Apply(body,"off",r.Efforts,r);
        Check(!body.Any(),"unsupported thinking level omitted");
        Reasoning.Apply(body,"high",r.Efforts,r);
        Check(Data(body).Get("reasoning").S("effort")=="high","Responses effort passed");
        store.Change(c=>RemoteModel.Delete(c,r.Id));
        Check(store.Config.Remotes.Count==1&&!store.Config.Keys.ContainsKey(r.Id),"remove model and secret together");
        Check(ContextBudget.Threshold(262144,default)==235930&&ContextBudget.Threshold(32768,default)==29492,"90 percent of the full context window");
        Check(ContextBudget.Threshold(262144,Data(new{thresholdRatio=.99,headroomFraction=.5}))==259523,"obsolete reserve is ignored");
        Check(ContextBudget.Threshold(262144,Data(new{thresholdRatio=0}))==235930,"invalid input uses the default percentage");
        var counts=new[]{7900,6500,500};
        var starts=new[]{0,2,4};
        Dictionary<string,object> Make(int offset,int cap)=>new(){{"offset",offset},{"cap",cap}};
        Task<JsonElement> Count(object request,CancellationToken _)=>Task.FromResult(Data(new{count=counts[Data(request).N("offset")/2],limit=8192}));
        var auto=await ContextBudget.Fit(Make,starts,0,65536,Count,default,4800);
        var fit=await ContextBudget.Fit(Make,starts,0,65536,Count,default);
        Check(auto.Compress&&fit.Omitted==1&&(int)fit.Request["offset"]==2&&(int)fit.Request["cap"]==1652,"compaction precedes trimming, effective length capped at engine limit");
        Check(fit.Input==6500,"live prompt count excludes template margin");
        foreach(long size in new long[]{4096,8192,16384,32768,65536,131072,262144}){
          for(int percent=10;percent<=99;percent++){
            var threshold=ContextBudget.Threshold(size,Data(new{thresholdRatio=percent/100.0}));
            if(threshold!=(size*percent+99)/100)throw new Exception($"Unexpected threshold {size} {percent}%");
            var input=threshold-1;
            Task<JsonElement> Tokens(object request,CancellationToken _)=>Task.FromResult(Data(new{count=input,limit=size}));
            var below=await ContextBudget.Fit(Make,starts,0,size,Tokens,default,threshold,false);
            input++;
            var reached=await ContextBudget.Fit(Make,starts,0,size,Tokens,default,threshold,false);
            var room=size-(threshold-1)-ContextBudget.TemplateMargin(size);
            if(below.Compress||below.Omitted!=0||(int)below.Request["cap"]!=(room>=32768?0:room)||!reached.Compress||reached.Input!=threshold)
                throw new Exception($"Unexpected compaction decision {size} {percent}%");
          }
          Console.WriteLine("OK exact compaction boundary at every percentage from 10 to 99 for "+size);
        }
        var remotePlan=await ContextBudget.Fit(Make,starts,0,0,null,default);
        Check(remotePlan.Input>0&&remotePlan.Input==ContextBudget.Estimate(Data(remotePlan.Request)),"estimate input even with no declared window");
        var id=Guid.NewGuid().ToString();
        try{store.Organize("project",id,"create","name");throw new Exception("accepted empty workspace");}catch(ArgumentException){}
        store.Organize("project",id,"create"," ",new("folder","pine",[store.Root]));
        Check(store.Config.Projects[id].Name=="Connections","workspace folder required and supplies missing name");
    }
    // All requests use the isolated on-machine service. No external credentials or accounts.
    public static async Task Live(Store main,HttpClient client,string modelId){
        var store=new Store(Path.Combine(main.Root,"LocalProtocolTests"));
        foreach(var protocol in new[]{"chat","responses","messages"}){
            var apiKey=main.Config.Secret("service");
            var row=new{modelId,displayName="Prism example",mode="default",contexts=new[]{16384,32768,65536},defaultContext=32768,maxOutput=1024};
            store.Change(c=>RemoteModel.Save(c,Data(new{protocol,baseUrl=client.BaseAddress+"v1",apiKey,models=new[]{row}})));
            var remote=store.Config.Remotes.Last();
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(100));
            var text="";
            var agent=new Agent(new Strata(client),store,new Consent(),(kind,value)=>{if(kind=="delta")text+=Data(value).S("text");});
            var payload=Data(new{remoteId=remote.Id,chatId=Guid.NewGuid().ToString(),contextLimit=16384,messages=new[]{new{role="user",text="Reply only with OK."}}});
            var stats=await agent.Chat(payload,timeout.Token);
            Check(!string.IsNullOrWhiteSpace(text)&&Data(stats).Get("context").N("limit")==16384,protocol+" custom connector used wire ID and chat window for a real reply");
        }
    }
}
