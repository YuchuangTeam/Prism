using Prism;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

internal static class ExtraToolTests {
    static void Check(bool success,string name){
        if(!success)throw new Exception(name);
        Console.WriteLine("OK "+name);
    }
    sealed class Echo:HttpMessageHandler {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken ct){
            Check(r.Method==HttpMethod.Post&&r.Headers.Contains("X-Request-Id")&&r.Content!=null&&await r.Content.ReadAsStringAsync(ct)=="{}","HTTP method, header and JSON body");
            return new(HttpStatusCode.NotFound){Content=new StringContent("fixture")};
        }
    }
    public static async Task Verify(string fixture){
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var ct=stop.Token;
        string id=Guid.NewGuid().ToString("D"),project=Guid.NewGuid().ToString("D");
        string folder=Directory.CreateDirectory(Path.Combine(fixture,"Test tools")).FullName;
        var store=new Store(Path.Combine(fixture,"Test profile"));
        store.Organize("project",project,"create","test",new("code","blue",[folder]));
        store.Save(JsonSerializer.SerializeToElement(new{id,projectId=project,messages=new[]{new{role="user",text="go"}}}));
        store.Change(s=>s.SetAccess(id,"auto"));
        var consent=new Consent();
        Step? step=null;
        var tools=new Tools(store,id,consent,(k,v)=>step=(Step)v);
        Task<string> Run(string name,object args)=>tools.Run(new("id",name,JsonSerializer.Serialize(args)),ct);
        bool Grant(string choice)=>step is {State:"asking",Token:{} token}&&consent.Reply(token,choice);
        static JsonElement Body(string s){
            if(s.StartsWith("Tool failed")||s.StartsWith("Permission denied"))throw new Exception(s);
            return JsonSerializer.Deserialize<JsonElement>(s[(s.IndexOf('\n')+1)..]);
        }
        string path="sample.txt";
        string file=Path.Combine(folder,path);
        var write=Run("workspace_write",new{path,content="α β"});
        Check(!File.Exists(file)&&step!.Input.Contains("α β")&&Grant("chat")&&Body(await write).S("created")==path,"auto asks on first write and shows full content");
        Check(Body(await Run("workspace_write",new{path="again.txt",content="hello"})).S("created")=="again.txt","subsequent auto writes honor chat grant");
        Check((await Run("workspace_write",new{path,content="lost"})).StartsWith("Tool failed")&&File.ReadAllText(file)=="α β","create cannot overwrite");
        Check(store.Config.Policy(id,"workspace_edit")=="ask"&&store.Config.Policy(id,"shell")=="ask","write approval does not authorize other actions");
        store.Change(s=>s.SetAccess(id,"ask"));
        for(int i=0;i<2;i++){
            var next=Run("workspace_write",new{path=$"ask{i}.txt",content="ok"});
            Check(step!.OnceOnly&&Grant("once")&&Body(await next).N("bytes")==2,"strict asks every time even after auto grant");
        }
        var glob=Run("workspace_glob",new{pattern="**/*.txt"});
        store.Change(s=>s.SetAccess(id,"full"));
        Check(Body(await glob).Get("hits").GetArrayLength()==4,"full releases a pending search without another prompt");
        File.WriteAllText(file,"α β",Encoding.Unicode);
        var bad=await Run("workspace_edit",new{path,edits=new[]{new{old_text="α",new_text="A"},new{old_text="z",new_text="Z"}}});
        Check(bad.StartsWith("Tool failed")&&File.ReadAllText(file)=="α β","invalid second edit leaves original intact");
        var edit=await Run("workspace_edit",new{path,edits=new[]{new{old_text="α",new_text="A"},new{old_text="β",new_text="B"}}});
        Check(Body(edit).N("replacements")==2&&File.ReadAllText(file)=="A B"&&File.ReadAllBytes(file)[0]==255,"multi-edit preserves UTF16 BOM");
        Check(Body(await Run("workspace_grep",new{query="^a b$",regex=true})).Get("hits")[0].S("path")==path,"recursive content search returns matching paths");
        File.WriteAllText(Path.Combine(folder,"SKILL.md"),"local instructions");
        Check(Body(await Run("skill_read",new{path="SKILL.md"})).S("text")=="local instructions","skill data confined to workspace");
        Check((await Run("get_current_time",new{time_zone="America/New_York"})).Contains("America/New_York")&&
              (await Run("get_current_time",new{time_zone="Invalid/Zone"})).StartsWith("Tool failed"),"time zone applied, invalid zone rejected");
        Check((await Run("get_current_time",new{typo="Europe/Paris"})).Contains("typo"),"unknown arguments reported");
        Check((await Run("todo_write",new{items=new[]{new{text="review",status="completed"}}}))=="☑ review"&&
            (await Run("todo_read",new{}))=="☑ review","todo list is usable by subsequent calls");
        Check((await Run("http_request",new{url="http://localhost/test"})).StartsWith("Tool failed"),"general HTTP still blocks loopback");
        Check(WebTools.Failure(new HttpRequestException("missing",null,HttpStatusCode.NotFound)).Contains("404")&&
            WebTools.Failure(new HttpRequestException(HttpRequestError.NameResolutionError)).Contains("DNS"),"DNS and 404 failures are distinct");
        using var client=new HttpClient(new Echo());
        var args=JsonSerializer.SerializeToElement(new{method="POST",headers=new Dictionary<string,string>{{"X-Request-Id","test"}},body="{}"});
        var response=await WebTools.Request(WebTools.Address("https://example.org/"),args,ct,client);
        Check(response.Failed&&Body(response.Output).N("status")==404&&Body(response.Output).S("body")=="fixture","API errors include status and response body");
        var shell=Body(await Run("shell",new{command="Write-Output 'test-123'"}));
        Check(shell.N("exitCode")==0&&shell.S("output")=="test-123","PowerShell runs in noninteractive session "+shell.GetRawText());
        store.Change(s=>s.SetAccess(id,"auto"));
        var running=Run("shell",new{command="Start-Sleep -Seconds 10"});
        Check(Grant("chat"),"auto asks before command");
        await Task.Delay(350,ct);
        store.Change(s=>s.SetAccess(id,"ask"));
        Check((await running.WaitAsync(TimeSpan.FromSeconds(4))).StartsWith("Permission denied."),"changed permission cancels running command");
        store.Change(s=>{s.SetAccess(id,"auto");s.Grant(id,"http_request","a.example.org");});
        Check(store.Config.Policy(id,"http_request","a.example.org")=="allow"&&store.Config.Policy(id,"http_request","b.example.org")=="ask","API grants are scoped by host");
        store.Change(s=>s.SetAccess(id,"full"));
        tools=new Tools(store,id,consent,(k,v)=>step=(Step)v);
        File.Copy(Path.Combine(AppContext.BaseDirectory,"fixtures","blue.mp4"),Path.Combine(folder,"blue.mp4"));
        tools.Vision=true;
        var video=Body(await Run("media_read",new{path="blue.mp4",at_ms=200}));
        Check(video.N("width")==96&&video.N("height")==64&&tools.Images.Count==1,"video metadata and frame without playback");
        File.WriteAllBytes(Path.Combine(folder,"sample.jpg"),Convert.FromBase64String(tools.Images[0].Jpeg!));
        Check(Body(await Run("image_resize",new{path="sample.jpg",output="small.png",max_side=48})).N("bytes")>0,
            "new PNG from a verified source image");
        await Run("document_read",new{path="small.png"});
        Check(tools.Images.Count==2,"vision model receives workspace image");
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"runtime","control","python","python.exe"))){
            var sound=await Run("python",new{code="import wave\nwith wave.open('tone.wav','wb') as w:\n w.setparams((1,2,16000,0,'NONE','none'))\n w.writeframes(bytes(32000))"});
            var meta=Body(await Run("media_read",new{path="tone.wav"}));
            Check(meta.N("durationMs")==1000&&meta.N("sampleRate")==16000&&meta.N("channels")==1,"audio metadata without playback");
            Check(Body(await Run("date_math",new{date="2026-12-25",days=1})).N("isoWeekday")==6,"ISO date arithmetic");
            Check(Body(await Run("convert_units",new{value=32,from="F",to="C"})).N("value")==0,"temperature conversion");
            File.WriteAllText(Path.Combine(folder,"test.csv"),"a,b\n1,\"2,3\"");
            Check(Body(await Run("table_read",new{path="test.csv"})).Get("rows")[1][1].GetString()=="2,3","CSV preserves quoted fields");
            var result=Body(await Run("python",new{code="import sqlite3\ndb=sqlite3.connect('test.db')\ndb.execute('create table t(x)')\ndb.execute('insert into t values(42)')\ndb.commit()\ndb.close()\nprint('成功')"}));
            Check(result.S("output")=="成功"&&result.N("exitCode")==0,"Python input and output use UTF8");
            Check(Body(await Run("sqlite_query",new{path="test.db",sql="SELECT x FROM t"})).Get("rows")[0][0].GetInt32()==42&&
                (await Run("sqlite_query",new{path="test.db",sql="DELETE FROM t"})).StartsWith("Tool failed"),"read-only in-memory SQLite result, writes denied");
        }
        await ExtensionTests.Verify(store,id,folder,tools,ct);
        store.Organize("project",project,"rename","test",new("code","blue",[fixture]));
        store.Change(s=>s.SetAccess(id,"auto"));
        Check(store.Config.Policy(id,"shell")=="ask"&&store.Config.Policy(id,"workspace_write")=="ask","folder change revokes command and file permissions");
    }
}
