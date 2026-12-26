using System.Text.Json;
using System.Net;
using System.Net.Http;
using System.IO;
using Prism;

internal static class ExtensionTests {
    static void Check(bool ok,string label){
        if(!ok)throw new Exception(label);
        Console.WriteLine("OK "+label);
    }
    static JsonElement Json(object value)=>JsonSerializer.SerializeToElement(value,Store.Json);
    static JsonElement Data(string value){
        if(value.StartsWith("Tool failed")||value.StartsWith("Permission denied"))throw new Exception(value);
        return JsonSerializer.Deserialize<JsonElement>(value[(value.IndexOf('\n')+1)..]);
    }
    sealed class Transport:HttpMessageHandler {
        public int Count;
        public byte[]? Picture;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct){
            Count++;
            if(r.RequestUri!.AbsolutePath=="/headers"){
                Check(r.Headers.UserAgent.ToString().StartsWith("Prism/")&&r.Headers.GetValues("X-Test-Probe").Single()=="fixture"&&
                    r.Headers.Authorization?.Parameter=="fixture-token"&&r.Headers.Referrer?.Host=="example.org"&&r.Headers.Contains("Origin")&&
                    r.Headers.Contains("Accept-Encoding")&&r.Headers.Contains("Accept-Charset"),"HTTP default user agent, custom headers and bound authorization");
                return new(HttpStatusCode.OK){Content=new StringContent("Bearer fixture-token "+new string('h',34000)+"fixture-token")};
            }
            if(r.RequestUri.AbsolutePath=="/redirect"){
                return new(HttpStatusCode.Found){Headers={Location=new Uri("/next",UriKind.Relative)}};
            }
            if(r.RequestUri.AbsolutePath=="/next")
                return new(HttpStatusCode.Found){Headers={Location=new Uri("https://different.example/")}};
            if(r.RequestUri.AbsolutePath.StartsWith("/v1/")){
                bool audio=r.RequestUri.AbsolutePath=="/v1/audio/transcriptions";
                bool generate=r.RequestUri.AbsolutePath=="/v1/images/generations";
                Check((audio||generate||r.RequestUri.AbsolutePath=="/v1/images/edits")&&
                    r.Method==HttpMethod.Post&&r.Headers.Authorization?.Parameter=="test"&&
                    (generate?r.Content?.Headers.ContentType?.MediaType=="application/json":r.Content is MultipartFormDataContent)&&
                    (await r.Content!.ReadAsStringAsync(ct)).Contains("sample-model"),"service request "+r.RequestUri.AbsolutePath);
                return new(HttpStatusCode.OK){Content=audio?
                    System.Net.Http.Json.JsonContent.Create(new{text="speech test"}):
                    System.Net.Http.Json.JsonContent.Create(new{data=new[]{new{b64_json=Convert.ToBase64String(Picture!)}}})};
            }
            if(r.Method==HttpMethod.Delete)return new(HttpStatusCode.NoContent);
            var req=JsonSerializer.Deserialize<JsonElement>(await r.Content!.ReadAsStringAsync(ct));
            if(req.S("method")=="initialize"){
                var reply=new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("""{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}}}""")};
                reply.Headers.Add("Mcp-Session-Id","example");
                return reply;
            }
            Check(r.Headers.GetValues("Mcp-Session-Id").Single()=="example"&&r.Headers.Contains("MCP-Protocol-Version"),"MCP uses the negotiated session");
            if(req.S("method")=="notifications/initialized")return new(HttpStatusCode.Accepted);
            var result=req.S("method")=="tools/list"?"""{"tools":[{"name":"sum"}]}""":"""{"content":[{"type":"text","text":"42"}]}""";
            return new(HttpStatusCode.OK){Content=new StringContent("event: message\ndata: {\"jsonrpc\":\"2.0\",\"id\":2,\"result\":"+result+"}\n\n",System.Text.Encoding.UTF8,"text/event-stream")};
        }
    }
    public static async Task Verify(Store store,string id,string folder,Tools tools,CancellationToken ct){
        Task<string> Run(string name,object args)=>tools.Run(new("ext",name,JsonSerializer.Serialize(args)),ct);
        Check(Data(Tools.Locations("""{"generationtime_ms":0.1}""")).Get("results").GetArrayLength()==0,"geocoding normalizes empty results");
        var free=new Tools(store,Guid.NewGuid().ToString("D"),new Consent(),(_,_)=>{});
        Check((await free.Run(new("bad","python","""{"folder":1,"code":"print(1)"}"""),ct)).Contains("folder"),"explicit unbound folder fails");
        Check((await Run("workspace_move",new{path="again.txt",destination="sample.txt"})).StartsWith("Tool failed"),"rename never overwrites");
        Check(Data(await Run("workspace_move",new{path="again.txt",destination="new-name.txt"})).S("destination")=="new-name.txt","rename by safe handle");
        Check((await Run("workspace_delete",new{path="../new-name.txt"})).StartsWith("Tool failed"),"reject escape before delete");
        Check(Data(await Run("workspace_delete",new{path="new-name.txt"})).S("deleted")=="new-name.txt"&&!File.Exists(Path.Combine(folder,"new-name.txt")),"delete regular file only");
        Check(Data(await Run("skill_discover",new{})).Get("hits").GetArrayLength()==1,"discover workspace skills");
        tools.Worker=(instructions,_)=>Task.FromResult(new[]{instructions[0]});
        Check((await Run("skill_run",new{path="SKILL.md",goal="review"})).Contains("local instructions")&&!Tools.WorkerTool("task"),"skill execution is scoped and non-recursive");
        store.UpdatePersonal(Json(new{section="memory",enabled=true,items=Array.Empty<string>()}));
        await Run("memory_save",new{text="prefers tea"});
        await Run("memory_save",new{previous="prefers tea",text="prefers coffee"});
        Check(new Store(store.Root).Personal().Memories!.SequenceEqual(["prefers coffee"]),"memory upsert survives restart");
        var handler=new Transport();
        using var client=new HttpClient(handler);
        var redir=await WebTools.Request(new Uri("https://example.org/redirect"),Json(new{timeout=30}),ct,client);
        Check(handler.Count==2&&Data(redir.Output).S("location")=="https://different.example/","same-origin redirect only");
        var profile=ToolService.Create(Json(new{kind="http",name="test",address="https://example.org",model="Authorization",secret="Bearer fixture-token"}));
        var pages=new OutputPages();
        var headerArgs=Json(new{headers=new Dictionary<string,string>{
            ["Origin"]="https://example.org",["Referer"]="https://example.org/docs",["X-Test-Probe"]="fixture",
            ["Accept-Charset"]="utf-8",["Accept-Encoding"]="gzip"
        }});
        var outgoing=await WebTools.Request(new Uri("https://example.org/headers"),headerArgs,ct,client,pages,profile);
        var first=Data(outgoing.Output);
        var more=pages.Read(Json(new{output_id=first.S("outputId"),offset=first.N("nextOffset")}),_=>true);
        Check(first.Get("truncated").GetBoolean()&&!outgoing.Output.Contains("fixture-token")&&!more.Output.Contains("fixture-token"),"HTTP never echoes the configured token in either page");
        using var cross=new HttpRequestMessage(HttpMethod.Get,"https://elsewhere.example/");
        try{WebTools.Headers(cross,headerArgs,profile);throw new Exception("cross origin credentials");}
        catch(InvalidDataException){Check(!cross.Headers.Contains("Authorization"),"HTTP profile rejects other origins");}
        try{WebTools.Headers(cross,Json(new{headers=new{Authorization="illustration",Cookie="illustration",Host="illustration"}}));throw new Exception("invalid headers");}
        catch(InvalidDataException e){Check(new[]{"Authorization","Cookie","Host"}.All(s=>e.Message.Contains(s,StringComparison.OrdinalIgnoreCase))&&!e.Message.Contains("illustration"),"all rejected headers reported without contents");}
        var prefs=Json(new{kind="mcp",name="fixture",address="http://127.0.0.1:8911/mcp",secret="fake_secret"});
        Check(!Json(store.Services("serviceAdd",prefs)).GetRawText().Contains("fake_secret"),"connection secrets omitted from UI");
        var service=new Store(store.Root).ToolServices.Single();
        Check((await McpClient.Execute(service,Json(new{}),false,ct,client)).Output.Contains("sum"),"MCP SSE tool list");
        Check((await McpClient.Execute(service,Json(new{tool="sum",arguments="{}"}),true,ct,client)).Output.Contains("42"),"MCP tool call");
        Check(new Cron("*/15 8-17 * * 1-5").Matches(new DateTime(2026,12,25,9,15,0))&&!new Cron("0 9 * * 1-5").Matches(new DateTime(2026,12,26,9,0,0)),"cron range, step and weekdays");
        string job=Data(await Run("background_start",new{title="test",command="Write-Output 'job-ok'"})).S("id");
        for(int i=0;i<100&&Data(await Run("background_manage",new{id=job,action="status"})).Get("job").S("state")=="running";i++)await Task.Delay(80,ct);
        Check(Data(await Run("background_manage",new{id=job,action="status"})).S("log").Contains("job-ok"),"background execution and logs");
        string child=Data(await Run("background_start",new{title="temporary listener",command=
            "$l=[System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback,0); $l.Start(); Write-Output $l.LocalEndpoint.Port; Start-Sleep -Seconds 40"})).S("id");
        string unrelated=Guid.NewGuid().ToString("D"),branch=Guid.NewGuid().ToString("D");
        store.Save(Json(new{id=branch,projectId=store.JobProject(id),messages=new[]{new{role="user",text="branch"}}}));
        JsonElement Services(string owner,string? stop=null)=>Json(store.Jobs.RunningJobs(owner,"",stop));
        int testPort=0;
        for(int i=0;i<100&&!int.TryParse(Services(id).Rows().Single().S("log").Trim(),out testPort);i++)await Task.Delay(80,ct);
        bool Listening()=>System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(a=>a.Port==testPort);
        Check(testPort>0&&Listening(),"temporary background listener is active on an ephemeral port");
        var run=Services(branch).Rows().Single();
        Check(run.S("title")=="temporary listener"&&run.S("runId")!=""&&Services(unrelated,run.S("runId")).GetArrayLength()==0,
            "service scope includes branches and excludes unrelated chats");
        Check(Services(id,"previous-run").Rows().Single().Get("stopping").ValueKind==JsonValueKind.False&&Listening(),"stale stop leaves live service alone");
        Services(branch,run.S("runId"));
        for(int i=0;i<100&&(Services(id).GetArrayLength()>0||Listening());i++)await Task.Delay(60,ct);
        Check(!Listening()&&Services(id).GetArrayLength()==0&&Data(await Run("background_manage",new{id=child,action="status"})).Get("job").S("state")=="stopped",
            "stop from branch releases listener and removes service without deleting job");
        store.Jobs.Start();
        try{
            string key=Data(await Run("schedule_create",new{title="test",command="Write-Output 'trigger-ok'",webhook=true})).S("id");
            var cmd=store.Jobs.Hook(key).Split(' ');
            using var web=new HttpClient(new SocketsHttpHandler{UseProxy=false});
            Check((await web.PostAsync(cmd[3],null,ct)).StatusCode==HttpStatusCode.Forbidden,"local webhook refuses missing token");
            web.DefaultRequestHeaders.Authorization=new("Bearer",cmd[^1].Trim('"'));
            Check((await web.PostAsync(cmd[3],null,ct)).StatusCode==HttpStatusCode.Accepted,"authorized webhook starts predefined job");
            for(int i=0;i<80&&!Json(store.Jobs.View()).GetRawText().Contains("trigger-ok\\r");i++)await Task.Delay(80,ct);
            Check(Json(store.Jobs.View()).Rows().Any(r=>r.S("log").Contains("trigger-ok")),"webhook runs the fixed action");
            store.Jobs.Manage(key,"delete");
        }finally{store.Jobs.Dispose();}
        var clip=Data(await Run("video_analyze",new{path="blue.mp4",samples=3}));
        Check(clip.Get("timeline").GetArrayLength()==3&&tools.Images.Count==5,"timestamped video frame sequence");
        if(!Directory.Exists(Path.Combine(AppContext.BaseDirectory,"runtime","libraries")))return;
        const string path="search-fixture.js";
        await Run("workspace_write",new{path,content="app.listen(42);\nfoo foo\n"});
        foreach(var (query,regex,expected) in new[]{("listen(",false,1),(@"(?<=app\.)listen(?=\()",true,1),(@"(\w+) \1",true,2)}){
            var result=Data(await Run("workspace_grep",new{path,query,regex}));
            Check(result.Get("hits")[0].N("line")==expected,"grep single file "+query);
        }
        Check((await Run("workspace_grep",new{path,query="listen(",regex=true})).Contains("regex=false"),"invalid regular expression provides literal advice");
        await Run("workspace_delete",new{path});
        var medium=Data(await Run("python",new{code="print('A'*20000)"}));
        Check(medium.S("output").Trim().Length==20000&&!medium.Get("truncated").GetBoolean(),"Python output no 16k clip");
        var large=Data(await Run("python",new{code="print(('a'*100+'\\n')*800+'end')"}));
        string full=large.S("output");
        Check(full.EndsWith('\n')&&large.Get("truncated").GetBoolean(),"output page boundary follows complete line");
        for(int p=0;p<4&&large.N("nextOffset")>0;p++){
            large=Data(await Run("read_output",new{output_id=large.S("outputId"),offset=large.N("nextOffset")}));
            full+=large.S("output");
        }
        Check(!large.Get("truncated").GetBoolean()&&full.Replace("\r","").TrimEnd()==string.Concat(Enumerable.Repeat(new string('a',100)+"\n",800))+"end","read_output reconstructs every line without rerun");
        var other=new Store(Path.Combine(store.Root,"multi"));
        string project=Guid.NewGuid().ToString("D"),chat=Guid.NewGuid().ToString("D");
        string second=Directory.CreateDirectory(Path.Combine(other.Root,"second")).FullName;
        other.Organize("project",project,"create","multi",new("code","blue",[folder,second]));
        other.Save(Json(new{id=chat,projectId=project,messages=new[]{new{role="user",text="test"}}}));
        other.Change(s=>s.SetAccess(chat,"full"));
        var multi=new Tools(other,chat,new Consent(),(_,_)=>{});
        var pwd=Data(await multi.Run(new("two","shell","""{"command":"(Get-Location).Path","folder":2}"""),ct));
        Check(pwd.S("output").Trim().Equals(second,StringComparison.OrdinalIgnoreCase),"PowerShell explicitly selects workspace root 2");
        var cwd=Data(await multi.Run(new("two-py","python","""{"code":"import os; print(os.getcwd())","folder":2}"""),ct));
        Check(cwd.S("output").Trim().Equals(second,StringComparison.OrdinalIgnoreCase),"Python explicitly selects workspace root 2");
        var libs=Data(await Run("python",new{code="import numpy,pandas,matplotlib.pyplot,PIL,requests,pymysql,pg8000,quickjs\nprint('libraries-ok')"}));
        Check(libs.N("exitCode")==0&&libs.S("output").Contains("libraries-ok"),"Python science, database and sandbox imports "+libs.S("output"));
        Check(Data(await Run("sandbox",new{code="print(6*7); [typeof fetch,typeof require,typeof process]"})).S("output")=="42\n[\"undefined\",\"undefined\",\"undefined\"]","sandbox omits OS, filesystem and network bindings");
        Check((await Run("sandbox",new{code="while(true){}"})).StartsWith("Tool failed"),"sandbox ends infinite loop");
        var drawn=Data(await Run("image_generate",new{output="drawing.png",width=180,height=120,layers=new object[]{
            new{shape="ellipse",x=0,y=0,width=102,height=102,color="#333333"},new{shape="text",x=12,y=24,color="#fff",text="Prism"}}}));
        Check(drawn.N("bytes")>0,"model-authored layers render locally");
        handler.Picture=File.ReadAllBytes(Path.Combine(folder,"drawing.png"));
        var provider=ToolService.Create(Json(new{kind="image",name="image",address="http://127.0.0.1:9811/v1",model="sample-model",secret="test"}));
        Check((await Tools.Render(provider,"generate",null,"",ct,client)).Length>0&&
            (await Tools.Render(provider,"edit",handler.Picture,"drawing.png",ct,client)).Length>0,"compatible image service generation and edits");
        Check(await Tools.Transcribe(provider with{Kind="speech"},[1,2,3],"voice.wav","zh",ct,client)=="speech test","compatible speech service transcription");
        var speech=await Run("audio_transcribe",new{path="tone.wav"});
        Check(!speech.StartsWith("Tool failed")&&Data(speech).S("transcript")=="","offline Windows recognizer processes silent WAV "+speech);
        var spoken=Data(await Run("shell",new{command="Add-Type -AssemblyName System.Speech; $s=[System.Speech.Synthesis.SpeechSynthesizer]::new(); try{$s.SetOutputToWaveFile((Join-Path (Get-Location).Path 'voice.wav'));$s.Speak('你好，欢迎使用语音识别。')}finally{$s.Dispose()}"}));
        if(spoken.N("exitCode")==0&&File.Exists(Path.Combine(folder,"voice.wav"))){
            var transcript=Data(await Run("audio_transcribe",new{path="voice.wav"})).S("transcript");
            Console.WriteLine("Offline voice sample length: "+transcript.Length);
        }
        var edit=Data(await Run("image_edit",new{path="sample.jpg",output="adjust.png",x=1,width=36,height=18,rotate=90,effect="invert"}));
        Check(edit.N("bytes")>0,"local crop, color and rotation");
        foreach(string kind in new[]{"mysql","postgres"}){
            store.Services("serviceAdd",Json(new{kind,name=kind,address="127.0.0.1",account="fixture",model="db"}));
            Check((await Run(kind+"_query",new{sql="SELECT 1; DELETE FROM t"})).Contains("SELECT"),"invalid multi-statement SQL rejected "+kind);
        }
    }
}
