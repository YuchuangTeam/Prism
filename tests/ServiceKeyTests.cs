using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using Prism;

internal static class ServiceKeyTests {
    static void Check(bool value,string note){
        if(!value)throw new Exception(note);
        Console.WriteLine("OK "+note);
    }
    static string Token()=>Guid.NewGuid().ToString("N");
    static JsonElement Data(object value)=>JsonSerializer.SerializeToElement(value);
    public static async Task Verify(string root){
        var folder=Path.Combine(root,"Keys");
        var store=new Store(folder);
        var old=Token();
        store.Change(s=>{s.SetSecret("service",old);s.SetSecret("exa",Token());});
        store=new Store(folder);
        ServiceKeys.Initialize(store);
        Check(store.Config.ServiceKeys is [{Id:"service",Enabled:true}]&&ServiceKeys.Value(store.Config,"service")==old,"migrate original key without rotating it");
        try{ServiceKeys.Value(store.Config,"exa");throw new Exception("search secret accessible");}catch(InvalidOperationException){}
        var published=ServiceKeys.Digests(store.Config);
        Task Change(object data)=>ServiceKeys.Update(store,Data(data),digests=>{published=digests;return Task.CompletedTask;});
        await Change(new{action="add",name="desktop",mode="generate"});
        var id=store.Config.ServiceKeys!.Last().Id;
        var generated=ServiceKeys.Value(store.Config,id);
        Check(published.Length==2&&generated!=old&&store.Config.ServiceKeys!.Last().Suffix==generated[^4..],"additional key generated with masked suffix");
        var view=JsonSerializer.Serialize(store.Config.View(),Store.Json);
        var json=File.ReadAllText(Path.Combine(folder,"settings.json"));
        Check(!json.Contains(old)&&!json.Contains(generated)&&!view.Contains(old)&&!view.Contains(generated)&&
            !view.Contains(store.Config.Keys[id])&&!view.Contains(published.Last()),"no plaintext in settings or key material returned to UI");
        await Change(new{action="edit",name="laptop",id,mode="keep"});
        Check(ServiceKeys.Value(store.Config,id)==generated&&store.Config.ServiceKeys!.Last().Name=="laptop","rename preserves secret");
        await Change(new{action="disable",id});
        store=new Store(folder);
        Check(!store.Config.ServiceKeys!.Last().Enabled&&ServiceKeys.Digests(store.Config).Length==1&&published.Length==1,"disabled state survives restart");
        foreach(var value in new[]{generated,"short","invalid "+Token()}){
            try{await Change(new{action="add",name="another",mode="manual",value});throw new Exception("invalid key accepted");}
            catch(ArgumentException){}
        }
        var manual=Token();
        await Change(new{action="edit",id,name="laptop",mode="manual",value=manual});
        Check(!store.Config.ServiceKeys!.Last().Enabled&&ServiceKeys.Value(store.Config,id)==manual&&published.Length==1,"replacement keeps disabled state");
        await Change(new{action="enable",id});
        var calls=0;
        try{
            await ServiceKeys.Update(store,Data(new{action="remove",id}),digests=>{
                calls++;
                if(calls==1)throw new IOException("test");
                published=digests;return Task.CompletedTask;
            });
            throw new Exception("failed update accepted");
        }catch(IOException){}
        Check(calls==2&&published.Length==2&&ServiceKeys.Value(new Store(folder).Config,id)==manual,"failed sync restores last known keys");
        await Change(new{action="remove",id});
        await Change(new{action="remove",id="service"});
        store=new Store(folder);
        ServiceKeys.Initialize(store);
        Check(published.Length==0&&store.Config.ServiceKeys is []&&!store.Config.Keys.ContainsKey(id)&&
            !store.Config.Keys.ContainsKey("service")&&store.Config.Keys.ContainsKey("exa"),"removing all keys stays empty after restart, third-party credentials retained");
    }

    public static async Task Live(string root,int port){
        var store=new Store(Path.Combine(root,"Service"));
        store.Change(s=>s.Port=port);
        using var client=Strata.LocalClient();
        client.BaseAddress=new Uri($"http://127.0.0.1:{port}/");
        client.Timeout=TimeSpan.FromSeconds(8);
        async Task<HttpStatusCode> Status(string value,string path="v1/models",bool anthropic=false){
            using var req=new HttpRequestMessage(path=="v1/models"?HttpMethod.Get:HttpMethod.Post,path);
            if(anthropic)req.Headers.Add("x-api-key",value);
            else req.Headers.Add("Authorization","Bearer "+value);
            if(req.Method==HttpMethod.Post)req.Content=JsonContent.Create(new{digests=Array.Empty<string>()});
            using var res=await client.SendAsync(req);
            return res.StatusCode;
        }
        const HttpStatusCode ok=HttpStatusCode.OK, denied=HttpStatusCode.Unauthorized, noModel=HttpStatusCode.ServiceUnavailable;
        var first=Token();
        var second=Token();
        store.Change(s=>s.SetSecret("service",first));
        using(var backend=new Backend()){
            backend.Start(store);
            await backend.Ready.WaitAsync(TimeSpan.FromSeconds(30));
            var strata=new Strata(backend.Client);
            Task Change(object data)=>ServiceKeys.Update(store,Data(data),strata.SetServiceKeys);
            Check(await Status(first)==ok&&await Status(second)==denied,"original API key accepted on private test listener");
            await Change(new{action="add",name="second",mode="manual",value=second});
            var id=store.Config.ServiceKeys!.Last().Id;
            Check(await Status(first)==ok&&await Status(second)==ok&&await Status(second,"v1/models",true)==ok,"both keys accepted on same running service");
            Check(await Status(second,"api/service/keys")==HttpStatusCode.NotFound&&await Status(first)==ok,"public credentials cannot change API keys");
            foreach(var path in new[]{"v1/chat/completions","v1/responses","v1/messages?beta=true"}){
                var anthropic=path.Contains("messages");
                Check(await Status(second,path,anthropic)==noModel&&await Status(Token(),path,anthropic)==denied,"authentication before model selection for "+path);
            }
            await Change(new{action="disable",id});
            Check(await Status(second)==denied&&await Status(second,"v1/messages",true)==denied&&await Status(first)==ok,"disable takes effect immediately on both protocols");
            await Change(new{action="enable",id});
            Check(await Status(second)==ok,"re-enabled credential works");
            await Change(new{action="edit",name="updated",id,mode="generate"});
            var rotated=ServiceKeys.Value(store.Config,id);
            Check(await Status(second)==denied&&await Status(rotated)==ok,"rotating one key invalidates old value immediately");
            await Change(new{action="remove",id});
            await Change(new{action="disable",id="service"});
            using var local=await backend.Client.GetAsync("v1/models");
            Check(await Status(rotated)==denied&&await Status(first)==denied&&local.IsSuccessStatusCode,"empty active set rejects external clients but keeps Prism connected");
        }
        using var restarted=new Backend();
        restarted.Start(new Store(store.Root));
        await restarted.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        Check(await Status(first)==denied&&await Status(second)==denied,"restart does not re-enable revoked keys");
    }
}
