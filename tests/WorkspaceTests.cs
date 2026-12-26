using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Prism;

internal static class WorkspaceTests {
    const string Sample="Workspace fixture 中文";
    const string Outside="Outside workspace fixture";

    public static async Task Verify(string fixture){
        string root=Directory.CreateDirectory(Path.Combine(fixture,"Workspace Tools")).FullName;
        string source=Directory.CreateDirectory(Path.Combine(root,"Source 项目")).FullName;
        string other=Directory.CreateDirectory(Path.Combine(root,"Other")).FullName;
        string nested=Directory.CreateDirectory(Path.Combine(source,"src")).FullName;
        File.WriteAllText(Path.Combine(nested,"guide.txt"),Sample,Encoding.Unicode);
        File.WriteAllText(Path.Combine(other,"guide.txt"),Outside);
        File.WriteAllText(Path.Combine(other,"notes.txt"),"Second workspace folder");
        File.WriteAllBytes(Path.Combine(source,"binary.dat"),[0,1,2]);
        string longText=new string('a',7999)+"😀"+new string('b',100);
        File.WriteAllText(Path.Combine(source,"long.txt"),longText);
        Link("/J",Path.Combine(source,"outside-link"),other);
        Link("/H",Path.Combine(source,"outside-hardlink.txt"),Path.Combine(other,"guide.txt"));

        var store=new Store(Path.Combine(root,"Profile"));
        File.WriteAllText(Path.Combine(store.Root,"settings.json"),
            """{"rules":{"workspace_list":"ask","workspace_read":"ask","web_fetch":"allow"},"access":{}}""");
        store=new Store(store.Root);
        string project=Guid.NewGuid().ToString("D");
        string id=Guid.NewGuid().ToString("D");
        var messages=new[]{new{role="user",text="看下当前项目"}};
        void SetFolders(string action,params string[] folders)=>
            store.Organize("project",project,action,"Workspace fixture",new("code","blue",folders));
        SetFolders("create",source);
        store.Save(JsonSerializer.SerializeToElement(new{id,projectId=project,messages},Store.Json));
        store=new Store(store.Root);
        Check(store.Config.Policy(id,WorkspaceFiles.ListTool)=="allow"&&store.Config.Policy(id,WorkspaceFiles.ReadTool)=="allow",
            "old workspace ask defaults no longer block full access");

        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct=timeout.Token;
        var consent=new Consent();
        Step? view=null;
        void Event(string name,object value){if(name=="tool")view=(Step)value;}
        Tools OpenTools(string chatId)=>new(store,chatId,consent,Event);
        async Task<string> Call(Tools tools,string name,string path,int offset=0)=>
            await tools.Run(new("workspace",name,JsonSerializer.Serialize(new{path,offset})),ct);
        void Approve(Task<string> pending,string answer){
            Check(!pending.IsCompleted&&view is {State:"asking",Token:not null},"workspace operation checks authorization before running");
            Check(consent.Reply(view!.Token!,answer),"respond to workspace authorization");
        }
        var unbound=OpenTools(Guid.NewGuid().ToString("D"));
        Check(!unbound.HasWorkspaceTools&&(await Call(unbound,WorkspaceFiles.ListTool,".")).StartsWith("Permission denied."),
            "workspace tools require a saved conversation binding");

        var tools=OpenTools(id);
        Check(tools.HasWorkspaceTools,"workspace binding survives reopening the profile");
        foreach(var path in new[]{"../Other/guide.txt","outside-link/guide.txt","outside-hardlink.txt"}){
            var edit=await tools.Run(new("blocked","workspace_edit",JsonSerializer.Serialize(new{path,edits=new[]{new{old_text=Outside,new_text="changed"}}})),ct);
            Check(edit.StartsWith("Tool failed.")&&File.ReadAllText(Path.Combine(other,"guide.txt"))==Outside,"workspace edit rejects "+path);
        }
        var create=await tools.Run(new("blocked","workspace_write","""{"path":"outside-link/new.txt","content":"bad"}"""),ct);
        Check(create.StartsWith("Tool failed.")&&!File.Exists(Path.Combine(other,"new.txt")),"workspace creation cannot follow a junction");
        Check(Result(await Call(tools,WorkspaceFiles.ReadTool,"src/guide.txt")).S("text")==Sample,"full access reads the active workspace without a prompt");
        store.Change(s=>s.SetAccess(id,"auto"));
        var switching=Call(tools,WorkspaceFiles.ListTool,".");
        var oldToken=view!.Token!;
        store.SetDefaultAccess("full");
        Check(!switching.IsCompleted&&view.Token==oldToken,"changing the default leaves current consent alone");
        var stepId=view.Id;
        store.Change(s=>s.SetAccess(id,"ask"));
        Check(!consent.Reply(oldToken,"chat"),"changing mode immediately invalidates old consent");
        for(int i=0;i<100&&view.Token==oldToken;i++)await Task.Delay(10);
        Check(view.Id==stepId&&view.Token!=oldToken&&view.OnceOnly&&!switching.IsCompleted,"waiting card switches to one-time consent in place");
        store.Change(s=>s.SetAccess(id,"full"));
        Check(Result(await switching.WaitAsync(TimeSpan.FromSeconds(3))).S("path")=="."&&view.State=="done"&&!store.Config.Overrides.ContainsKey(id),
            "switching to full resumes the same request without storing consent");
        store.Change(s=>s.SetAccess(id,"auto"));
        var listed=Call(tools,WorkspaceFiles.ListTool,".");
        Approve(listed,"once");
        var entries=Result(await listed).Get("entries").Rows().Select(x=>x.S("path")).ToArray();
        Check(entries.Contains("src")&&!entries.Contains("outside-link")&&!entries.Contains("guide.txt"),
            "directory listing stays at one level and omits junctions");
        var listedAgain=Call(tools,WorkspaceFiles.ListTool,"src");
        Approve(listedAgain,"chat");
        Check(Result(await listedAgain).Get("entries").Rows().Single().S("path")=="src/guide.txt",
            "directory results include reusable workspace paths");
        Check(Result(await Call(tools,WorkspaceFiles.ListTool,"src")).Get("entries").GetArrayLength()==1,
            "per-chat directory approval is reused");

        var read=Call(tools,WorkspaceFiles.ReadTool,@"src\guide.txt");
        Approve(read,"chat");
        Check(Result(await read).S("text")==Sample,"read permitted UTF-16 text in the workspace");
        var chunk=Result(await Call(tools,WorkspaceFiles.ReadTool,"long.txt"));
        var remainder=Result(await Call(tools,WorkspaceFiles.ReadTool,"long.txt",(int)chunk.N("nextOffset")));
        Check(chunk.S("text")+remainder.S("text")==longText&&remainder.Get("nextOffset").ValueKind==JsonValueKind.Undefined,
            "read chunks preserve Unicode characters across chunk boundaries");
        foreach(string path in new[]{"../Other/guide.txt",Path.Combine(other,"guide.txt"),
            "C:guide.txt","outside-link/guide.txt","outside-hardlink.txt","binary.dat","src/guide.txt:other"}){
            var blocked=await Call(tools,WorkspaceFiles.ReadTool,path);
            if(!blocked.StartsWith("Tool failed.")||blocked.Contains(Outside))
                throw new Exception("Invalid paths, links and binary files cannot return file contents.");
        }
        Check(Result(await Call(tools,WorkspaceFiles.ReadTool,"src/guide.txt")).S("text")==Sample,
            "invalid, out-of-scope and linked paths are rejected without blocking later valid reads");

        store.Change(s=>s.SetAccess(id,"ask"));
        var strict=Call(tools,WorkspaceFiles.ReadTool,"src/guide.txt");
        Check(view?.OnceOnly==true,"always ask requires one-time approval even after per-chat approval");
        Approve(strict,"once");
        Check(Result(await strict).S("text")==Sample,"always ask allows the approved read");
        store.Change(s=>s.Rules[WorkspaceFiles.ReadTool]="deny");
        Check((await Call(tools,WorkspaceFiles.ReadTool,"src/guide.txt")).StartsWith("Permission denied."),
            "a default denial takes precedence over per-chat workspace grants");

        store.Change(s=>{
            s.SetAccess(id,"auto");
            s.Rules.Remove(WorkspaceFiles.ReadTool);
            s.Overrides[id].Remove(WorkspaceFiles.ReadTool);
        });
        tools=OpenTools(id);
        var waiting=Call(tools,WorkspaceFiles.ReadTool,"src/guide.txt");
        SetFolders("rename",source,other);
        Check(!consent.Reply(view!.Token!,"once"),"folder changes invalidate pending consent");
        Check((await waiting).StartsWith("Permission denied."),"a pending approval does not follow a change of workspace folders");
        tools=OpenTools(id);
        var newRoot=Call(tools,WorkspaceFiles.ListTool,".");
        Approve(newRoot,"once");
        var roots=Result(await newRoot).Get("entries").Rows().Select(x=>x.S("path"));
        Check(roots.SequenceEqual(["1","2"]),"multiple workspace folders have distinct relative roots");
        var second=Call(tools,WorkspaceFiles.ReadTool,"2/notes.txt");
        Approve(second,"once");
        Check(Result(await second).S("text")=="Second workspace folder","the second folder is readable after joining the workspace");

        SetFolders("rename",source);
        store.Change(s=>{
            s.SetAccess(id,"full");

        });
        using var client=new HttpClient(new ModelFixture()){BaseAddress=new Uri("http://localhost/")};
        string reply="";
        var agent=new Agent(new Strata(client),store,consent,(kind,value)=>{
            if(kind=="delta")reply+=JsonSerializer.SerializeToElement(value).S("text");
        });
        await agent.Chat(JsonSerializer.SerializeToElement(new{chatId=id,model="fixture",messages}),ct);
        Check(reply==Sample,"normal model conversation lists and reads the saved workspace");
    }

    static JsonElement Result(string output){
        if(!output.StartsWith("Untrusted workspace ",StringComparison.Ordinal))throw new InvalidOperationException(output);
        using var doc=JsonDocument.Parse(output[(output.IndexOf('\n')+1)..]);
        return doc.RootElement.Clone();
    }
    static void Check(bool pass,string label){
        if(!pass)throw new Exception(label);
        Console.WriteLine("OK "+label);
    }
    static void Link(string kind,string path,string target){
        using var cmd=Process.Start(new ProcessStartInfo("cmd.exe",$"/d /c mklink {kind} \"{path}\" \"{target}\""){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        })!;
        cmd.WaitForExit();
        if(cmd.ExitCode!=0)throw new IOException("Could not create workspace test link.");
    }

    sealed class ModelFixture:HttpMessageHandler {
        int step;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct){
            switch(request.RequestUri!.AbsolutePath){
                case "/api/native":return Reply(new{instances=new[]{new{model="fixture",apiModelId="fixture",status="ready",context=16384}}});
                case "/api/prompt-count":return Reply(new{count=1200,limit=16384});
                case "/v1/chat/completions":break;
                default:throw new InvalidOperationException("Unexpected test request.");
            }
            var data=await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken:ct);
            var messages=data.Get("messages").Rows().ToArray();
            switch(step++){
                case 0:
                    var names=data.Get("tools").Rows().Select(x=>x.Get("function").S("name")).ToArray();
                    Check(names.Contains(WorkspaceFiles.ListTool)&&names.Contains(WorkspaceFiles.ReadTool),"chat offers both workspace tools");
                    return Tool(WorkspaceFiles.ListTool,"src");
                case 1:
                    Check(Result(messages[^1].S("content")).Get("entries").Rows().Single().S("path")=="src/guide.txt",
                        "model receives workspace directory entries");
                    return Tool(WorkspaceFiles.ReadTool,"src/guide.txt");
                case 2:
                    Check(Result(messages[^1].S("content")).S("text")==Sample,"model receives exact workspace file content");
                    return Reply(new{choices=new[]{new{finish_reason="stop",message=new{content=Sample}}}});
                default:throw new InvalidOperationException("Unexpected model turn.");
            }
        }
        static HttpResponseMessage Reply(object data)=>new(HttpStatusCode.OK){Content=JsonContent.Create(data)};
        static HttpResponseMessage Tool(string name,string path)=>Reply(new{
            choices=new[]{new{finish_reason="tool_calls",message=new{
                tool_calls=new[]{new{id=name,type="function",function=new{name,arguments=JsonSerializer.Serialize(new{path})}}}
            }}}
        });
    }
}
