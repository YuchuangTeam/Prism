using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;
using Prism;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Windows.Interop;

internal static class Test {
    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd,IntPtr hdc,uint flags);
    static void Check(bool pass,string note){if(!pass)throw new Exception(note);Console.WriteLine("OK "+note);}
    static int Port(){using var l=new TcpListener(IPAddress.Loopback,0);l.Start();return ((IPEndPoint)l.LocalEndpoint).Port;}
    static async Task TestTools(Store store) {
        var id=Guid.NewGuid().ToString("D");var gate=new Consent();Step? view=null;
        var tools=new Tools(store,id,gate,(k,v)=>{if(k=="tool")view=(Step)v;});
        var ct=CancellationToken.None;
        Check(await tools.Run(new("1","calculate","{\"expression\":\"12 * 7\"}"),ct)=="84","calculation");
        foreach(var (expression,expected) in new[]{("46341*46341","2147488281"),("2147483647+1","2147483648"),
            ("(0-46341)*46341+0.5","-2147488280.5"),("9007199254740993+0","9007199254740993"),
            ("sqrt(4)","2"),("2^3","8"),("-2**2","-4"),("2**3**2","512"),("1e9+6%4","1000000002"),
            ("(-17)%5","3"),("17%-5","-3"),("round(2.5)","3"),("round_even(2.5)","2"),("ln(e)","1"),
            ("round(2.675, 2)","2.68"),("round(-2.675,2)","-2.68"),("round_even(2.625,2)","2.62"),("round(1250,-2)","1300"),
            ("log10(100)","2"),("2^96","79228162514264337593543950336"),("1e29","100000000000000000000000000000"),
            ("0.1+0.2","0.3"),("-5//2","-3")})
            Check(await tools.Run(new("large","calculate",JsonSerializer.Serialize(new{expression})),ct)==expected,"wide calculation "+expression);
        foreach(var expression in new[]{"2^9999999","sqrt(-1)","1+++*3","7/0","0/0","1+","round(1,2,3)","round(1,1.5)"}){
            var result=await tools.Run(new("invalid","calculate",JsonSerializer.Serialize(new{expression})),ct);
            Check(result.StartsWith("Tool failed.")&&view?.State=="error"&&!tools.PermissionDenied,
                "malformed or non-finite calculation is a tool error, never a denial: "+expression);
        }
        Check(await tools.Run(new("valid","calculate","{\"expression\":\"7*8\"}"),ct)=="56"&&view?.State=="done",
            "a corrected expression still works in the same reply");
        Check(store.Config.Policy(id,"web_search")=="allow"&&!store.Config.Rules.ContainsKey("web_search"),"search is automatic without a toggle");
        Check(store.Config.Policy(id,"web_fetch")=="allow","full access by default");
        store.Change(s=>s.SetAccess(id,"ask"));
        Check(new Store(store.Root).Config.Policy(id,"web_search")=="ask","strict mode persists");
        var strict=tools.Run(new("strict","web_search","{\"query\":\"Prism\"}"),ct);
        Check(view?.OnceOnly==true&&!strict.IsCompleted,"strict search asks each time");
        gate.Reply(view!.Token!,"reject");await strict;
        store.Change(s=>s.SetAccess(id,"auto"));
        Check(store.Config.Policy(id,"web_search")=="allow"&&store.Config.Policy(id,"web_fetch")=="ask","automatic mode asks on new sites");
        store.Change(s=>s.SiteRules["trusted.test"]="allow");
        Check(store.Config.Policy(id,"web_fetch","trusted.test")=="allow","automatic mode honors trusted sites");
        store.Change(s=>s.SiteRules.Clear());
        var call=new Call("a","web_fetch","{\"url\":\"https://example.org/\"}");
        var pending=tools.Run(call,ct);
        Check(view?.State=="asking"&&!pending.IsCompleted,"wait for approval");
        Check(!gate.Reply("other","once"),"reject stale reply");
        Check(gate.Reply(view!.Token!,"reject"),"handle denial");
        await pending;
        Check(view.State=="denied","request not executed");
        Check((await tools.Run(call,ct)).StartsWith("Permission denied")&&tools.PermissionDenied,
            "an explicit denial still prevents retries");
        store.Change(s=>s.SetAccess(id,"ask"));
        var task=tools.Run(new("b","calculate","{\"expression\":\"2*3\"}"),ct);
        string token=view.Token!;
        Check(!task.IsCompleted&&view.OnceOnly,"chat mode immediately applies to new calls");
        store.Change(s=>s.SetAccess(id,"auto"));
        Check(await task.WaitAsync(TimeSpan.FromSeconds(3))=="6"&&!gate.Reply(token,"once"),"changing chat mode releases pending calculation and expires old card");
        store.Change(s=>s.SetAccess(id,"full"));
        var implicitId=Guid.NewGuid().ToString("D");
        store.Save(JsonSerializer.SerializeToElement(new{id=implicitId,messages=new[]{new{role="user",text="saved"}}}));
        store.SetDefaultAccess("ask");
        var reloaded=new Store(store.Root).Config;
        Check(reloaded.AccessFor(id)=="full"&&reloaded.AccessFor(implicitId)=="full"&&reloaded.AccessFor(Guid.NewGuid().ToString())=="ask",
            "defaults only affect new chats, including after a restart");
        store.Delete(implicitId);
        store.SetDefaultAccess("full");
        store.Change(s=>s.SetAccess(id,"auto"));
        store.Change(s=>s.Grant(id,"web_fetch","approved.test"));
        Check(store.Config.Policy(id,"web_fetch","approved.test")=="allow"&&store.Config.Policy(id,"web_fetch","other.test")=="ask","chat approval is limited to the chosen host");
        Check(!WebTools.Public(IPAddress.Parse("127.0.0.1"))&&!WebTools.Public(IPAddress.Parse("::ffff:192.168.1.5"))&&!WebTools.Public(IPAddress.Parse("169.254.169.254")),"local fetch guard");
        using var cancel=new CancellationTokenSource();
        tools=new Tools(store,id,gate,(k,v)=>{if(k=="tool")view=(Step)v;});
        var call2=tools.Run(new("c","web_fetch","{\"url\":\"https://example.org/\"}"),cancel.Token);
        cancel.Cancel();
        try{await call2;throw new Exception("cancel ignored");}catch(OperationCanceledException){}
        Check(view.State=="stopped","cancel pending approval");
        store.Change(s=>{s.SetAccess(id,"full");s.Overrides[id]=new(){["web_fetch"]="deny"};});
        Check(store.Config.Policy(id,"web_fetch")=="deny","full access respects per-tool denial");
        store.Change(s=>s.SetAccess(id,"ask"));store.Delete(id);
        Check(!store.Config.Overrides.ContainsKey(id)&&!store.Config.Access.ContainsKey(id),"chat permission cleanup");
        var project=Guid.NewGuid().ToString("D");
        store.Organize("project",project,"create","Prism test",new("coffee","blue",[store.Root,store.Root]));
        var created=store.Config.Projects[project].Created;
        store.Organize("project",project,"rename","Prism",new("code","pine",[store.Root,store.Root]));
        store.Organize("project",project,"pin");
        var item=JsonSerializer.SerializeToElement(new{id,title="Initial",projectId=project,updated=1,messages=Array.Empty<object>()});
        store.Save(item);
        store.Organize("chat",id,"rename","Updated");
        store.Organize("chat",id,"pin");
        store.Organize("chat",id,"archive");
        store.Save(item);
        var restored=new Store(store.Root);
        Check(restored.Config.Labels[id] is {Name:"Updated",Pinned:true,Archived:true}&&restored.Config.Projects[project].Pinned,"sidebar metadata survives new snapshots and restart");
        var changed=restored.Config.Projects[project];
        Check(created>0&&changed.Created==created&&changed.Updated>=created&&changed.Details is {Icon:"code",Color:"pine"}&&
            changed.Details.Folders.SequenceEqual(new[]{store.Root}),"workspace folder, icon, color and dates survive edits and restart");
        store.Organize("chat",id,"restore");
        store.Organize("project",project,"archive");
        Check(!store.Config.Labels[id].Archived&&store.Config.Projects[project].Archived&&store.Read(id).S("projectId")==project,"workspace archive preserves membership");
        store.Save(JsonSerializer.SerializeToElement(new{id,projectId=project,messages=new[]{new{role="user",text="test"}}}));
        bool blocked=false;
        try{restored.Save(JsonSerializer.SerializeToElement(new{id,messages=Array.Empty<object>()}));}
        catch(InvalidOperationException){blocked=true;}
        Check(blocked&&restored.Read(id).S("projectId")==project,"existing conversations cannot change workspaces");
        store.Delete(id);
        Check(store.List().Count==0&&!store.Config.Labels.ContainsKey(id),"permanent removal clears sidebar data");
        store.Change(s=>s.Projects.Remove(project));
    }
    static async Task TestComputerUse(){
        var root=Path.Combine(Path.GetTempPath(),"PrismComputerTest-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            var store=new Store(root);
            var id=Guid.NewGuid().ToString("D");
            Check(store.Config.Policy(id,"computer_tree")=="deny"&&store.Config.Policy(id,"computer_click")=="deny","computer use is off by default");
            var off=new Tools(store,id,new Consent(),(_,_)=>{});
            Check(!off.HasComputerTools&&!off.Enabled().Any(t=>JsonSerializer.SerializeToElement(t).Get("function").S("name").StartsWith("computer_")),"computer tools are hidden until enabled");
            store.Change(s=>{s.ComputerUse=true;s.SetAccess(id,"auto");});
            var on=new Tools(store,id,new Consent(),(_,_)=>{});
            Check(on.HasComputerTools&&on.Enabled().Any(t=>JsonSerializer.SerializeToElement(t).Get("function").S("name")=="computer_click"),"computer tools are offered when enabled");
            Check(store.Config.Policy(id,"computer_tree")=="allow"&&store.Config.Policy(id,"computer_wait")=="allow"&&store.Config.Policy(id,"computer_click")=="ask","auto mode reads freely and asks before actions");
            Check(store.Config.Policy(id,"computer_window")=="ask"&&store.Config.Policy(id,"computer_window",null,true)=="allow","window actions require approval but listing does not");
            store.Change(s=>s.Grant(id,"computer_click",null));
            Check(store.Config.Policy(id,"computer_click")=="allow","chat approval covers a computer action");
            store.Change(s=>s.SetAccess(id,"ask"));
            Check(store.Config.Policy(id,"computer_tree")=="ask","strict mode asks even for observation");
            var gate=new Consent();
            Step? pending=null;
            var remote=new Tools(store,id,gate,(kind,value)=>{if(kind=="tool")pending=(Step)value;},remoteModel:true);
            var text=new string('a',75)+"\nlast line";
            var request=remote.Run(new("ui","computer_type",JsonSerializer.Serialize(new{text})),CancellationToken.None);
            Check(!request.IsCompleted&&pending is {OnceOnly:true,State:"asking"}&&pending.Input.EndsWith(text)&&
                (pending.Info.Contains("自定义模型")||pending.Info.Contains("configured model")),"computer consent shows full input and remote model disclosure");
            var oldToken=pending!.Token!;
            store.Change(s=>s.ComputerUse=false);
            Check((await request.WaitAsync(TimeSpan.FromSeconds(3))).StartsWith("Permission denied")&&!gate.Reply(oldToken,"once"),
                "switching computer use off immediately cancels pending consent and expires its card");
            store.Change(s=>{s.ComputerUse=true;s.SetAccess(id,"auto");});
            Check(store.Config.Policy(id,"computer_click")=="ask","re-enabling computer use never restores old grants");
            store.Change(s=>s.SetAccess(id,"full"));
            Check(store.Config.Policy(id,"computer_pointer")=="allow"&&store.Config.Policy(id,"computer_click")=="allow","full access allows enabled computer tools");
            store.Change(s=>s.ComputerUse=false);
            Check(store.Config.Policy(id,"computer_click")=="deny"&&!new Store(store.Root).Config.ComputerUse,"disabling hides every computer tool");
            store.Change(s=>s.ComputerUse=true);
            Check(new Store(store.Root).Config.ComputerUse,"computer use preference persists");
            var tools=new Tools(store,id,new Consent(),(_,_)=>{});
            var listed=await tools.Run(new("w","computer_window","{\"action\":\"list\"}"),CancellationToken.None);
            Check(listed.StartsWith("Visible windows"),"window list runs from the tool");
            var bad=await tools.Run(new("b","computer_pointer","{\"action\":\"fly\",\"x\":1,\"y\":1}"),CancellationToken.None);
            Check(bad.StartsWith("Tool failed"),"invalid pointer action reports a tool error");
            var after=await tools.Run(new("w2","computer_window","{\"action\":\"list\"}"),CancellationToken.None);
            Check(after.StartsWith("Visible windows"),"a recoverable error does not disable the tool for the turn");
        } finally { try{Directory.Delete(root,true);}catch{} }
    }
    static void TestUpdateStatus(){
        var snapshot=JsonSerializer.SerializeToElement(new{
            engine="0.1.94",control="0.1.96",controlRestart=true,instances=Array.Empty<object>(),
            installed=new{models=new[]{new{model="nemo",family="nemochonk",ready=true,context=262144,
                tuning=new{ling_mtp="auto",temperature=1},draft=new{name="DMTP-5",enabled=false,ready=false,bytes=3200000000L,path="private"}}}},
            service=new{},catalog=Array.Empty<object>(),checking=false,
            jobs=new[]{new{kind="update",state="running",updates=new[]{new{id="strata-nemochonk",phase="download",percent=43}}}}
        });
        var status=JsonSerializer.SerializeToElement(Strata.Status(snapshot),Store.Json);
        var model=status.Get("models")[0];
        Check(model.Get("draft").S("name")=="DMTP-5"&&model.Get("draft").N("bytes")==3200000000L&&!model.Get("draft").Get("enabled").GetBoolean()
            &&model.Get("draft").Get("path").ValueKind==JsonValueKind.Undefined&&model.Get("tuning").S("ling_mtp")=="auto",
            "draft recommendations pass through alongside automatic model settings without file paths");
        Check(status.S("control")=="0.1.96"&&status.S("engine")=="0.1.94"&&status.Get("controlRestart").GetBoolean(),
            "installed Control version and pending restart reach the window separately from the general engine");
        var update=status.Get("jobs")[0].Get("updates")[0];
        Check(update.S("id")=="strata-nemochonk"&&update.S("phase")=="download"&&update.N("percent")==43,
            "engine identity, phase and download progress reach the window");
    }
    static void TestProtocolStreaming(){
        static JsonElement J(string json){using var d=JsonDocument.Parse(json);return d.RootElement.Clone();}
        var ready=new List<Call>();
        var reply=new ModelProtocol.Completion((_,_)=>{}){OnCallReady=ready.Add};
        reply.Accept("chat",J("""{"choices":[{"delta":{"tool_calls":[{"index":0,"id":"call_a","function":{"name":"computer_click","arguments":"{\"target\":"}}]}}]}"""),false);
        Check(ready.Count==0&&reply.Calls().Length==1,"early call waits for complete arguments");
        reply.Accept("chat",J("""{"choices":[{"delta":{"tool_calls":[{"index":0,"function":{"arguments":"\"e12\"}"}}]}}]}"""),false);
        Check(ready.Count==1&&ready[0].Id=="call_a"&&ready[0].Args=="{\"target\":\"e12\"}","tool call runs as soon as its arguments are complete");
        reply.Accept("chat",J("""{"choices":[{"delta":{"tool_calls":[{"index":1,"id":"call_b","function":{"name":"computer_key","arguments":"{\"keys\":"}},{"index":2,"id":"call_c","function":{"name":"computer_wait","arguments":"{\"ms\":100}"}}]}}]}"""),false);
        Check(ready.Count==1,"later calls wait in order for the earlier call");
        reply.Accept("chat",J("""{"choices":[{"delta":{"tool_calls":[{"index":1,"function":{"arguments":"\"enter\"}"}}]},"finish_reason":"tool_calls"}]}"""),false);
        Check(ready.Count==3&&ready[1].Id=="call_b"&&ready[2].Id=="call_c"&&reply.Calls().Select(c=>c.Id).SequenceEqual(new[]{"call_a","call_b","call_c"}),"calls are published and replayed in order with stable ids");
        ready.Clear();
        var msg=new ModelProtocol.Completion((_,_)=>{}){OnCallReady=ready.Add};
        msg.Accept("messages",J("""{"type":"content_block_start","index":0,"content_block":{"type":"tool_use","id":"toolu_1","name":"computer_wait","input":{}}}"""),false);
        Check(ready.Count==0,"anthropic call waits for partial json");
        msg.Accept("messages",J("""{"type":"content_block_delta","index":0,"delta":{"type":"input_json_delta","partial_json":"{\"ms\":250}"}}"""),false);
        Check(ready.Count==1&&ready[0].Id=="toolu_1"&&ready[0].Args=="{\"ms\":250}","anthropic arguments stream into an early call");
        msg.Accept("messages",J("""{"type":"content_block_stop","index":0}"""),false);
        Check(ready.Count==1&&msg.Calls().Length==1,"completed block does not duplicate the call");
        ready.Clear();
        var resp=new ModelProtocol.Completion((_,_)=>{}){OnCallReady=ready.Add};
        resp.Accept("responses",J("""{"type":"response.output_item.added","output_index":0,"item":{"type":"function_call","call_id":"call_r","name":"computer_tree","arguments":""}}"""),false);
        resp.Accept("responses",J("""{"type":"response.function_call_arguments.delta","output_index":0,"delta":"{\"mode\":\"full\"}"}"""),false);
        Check(ready.Count==1&&ready[0].Id=="call_r"&&ready[0].Name=="computer_tree","responses arguments publish the call early");
        resp.Accept("responses",J("""{"type":"response.function_call_arguments.done","output_index":0,"arguments":"{\"mode\":\"full\"}"}"""),false);
        resp.Accept("responses",J("""{"type":"response.output_item.done","output_index":0,"item":{"type":"function_call","call_id":"call_r","name":"computer_tree","arguments":"{\"mode\":\"full\"}"}}"""),false);
        Check(ready.Count==1,"responses completion events do not duplicate the call");
    }
    static string IdOf(string tree,string role,string name){
        foreach(var line in tree.Split('\n')){
            var m=System.Text.RegularExpressions.Regex.Match(line.Trim(),"^e(\\d+)\\s+"+System.Text.RegularExpressions.Regex.Escape(role)+"\\s+\""+System.Text.RegularExpressions.Regex.Escape(name)+"\"");
            if(m.Success)return "e"+m.Groups[1].Value;
        }
        throw new Exception("missing "+role+" "+name+" in tree:\n"+tree);
    }
    static async Task ComputerLiveTest(){
        var title="Prism Computer Self-Test "+Guid.NewGuid().ToString("N");
        var box=new System.Windows.Controls.TextBox{Text="Initial",Width=220,Height=26};
        var secret=new System.Windows.Controls.PasswordBox{Password="synthetic-hidden-value",Width=220,Height=24};
        System.Windows.Automation.AutomationProperties.SetName(box,"Name box");
        var check=new System.Windows.Controls.CheckBox{Content="Enable option"};
        var button=new System.Windows.Controls.Button{Content="Apply",Width=90,Height=28};
        var status=new System.Windows.Controls.TextBlock{Text="Idle"};
        button.Click+=(_,_)=>status.Text="Applied:"+box.Text;
        var panel=new System.Windows.Controls.StackPanel{Margin=new Thickness(12)};
        panel.Children.Add(new System.Windows.Controls.TextBlock{Text="Prism UIA self-test",Margin=new Thickness(0,0,0,6)});
        panel.Children.Add(box);panel.Children.Add(check);panel.Children.Add(button);panel.Children.Add(status);panel.Children.Add(secret);
        var window=new Window{Title=title,Width=320,Height=230,Left=40,Top=40,ShowInTaskbar=true,ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Content=panel};
        try{
            window.Show();
            await Task.Delay(450);
            // A service desktop reports IsWindowVisible=false even for a shown
            // WPF window. Supply only our own handle there. Control discovery,
            // element validation, and every UIA action still use Windows.
            var handle=new WindowInteropHelper(window).Handle;
            bool isolated=System.Diagnostics.Process.GetCurrentProcess().SessionId==0;
            bool shown=true;
            var fixture=new VisibleWindow(handle,(uint)Environment.ProcessId,title,"Prism.Tests",false,false);
            ComputerEngine Engine()=>isolated?new ComputerEngine{
                Windows=()=>shown?[fixture]:[],
                IsVisible=h=>shown&&handle==h
            }:new ComputerEngine{Windows=()=>ComputerInput.Windows(-1)};
            var engine=Engine();
            string tree1="",tree2="",list="",typedOutput="",clickOutput="";
            bool stale=false;
            try{
                await Task.Run(()=>{
                    tree1=engine.Tree(title,true,8,200,false);
                    var edit=IdOf(tree1,"Edit","Name box");
                    var btn=IdOf(tree1,"Button","Apply");
                    var chk=IdOf(tree1,"CheckBox","Enable option");
                    Check(!tree1.Contains("synthetic-hidden-value"),"password values stay out of the UI tree");
                    var other=Engine();
                    var nextTree=other.Tree(title,true,8,200,false);
                    Check(IdOf(nextTree,"Button","Apply")!=btn,"separate replies have separate element ids");
                    bool rejected=false;
                    try{other.Click(btn,false,"left");}catch(InvalidOperationException){rejected=true;}
                    Check(rejected,"another reply cannot act on a previous element id");
                    using var cancelled=new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
                    bool stopped=false;
                    try{engine.Run(()=>engine.Wait(4500,title),cancelled.Token);}catch(OperationCanceledException){stopped=true;}
                    Check(stopped,"a stopped wait cannot read the UI again");
                    if(isolated){
                        shown=false;
                        bool disappeared=false;
                        try{engine.Click(btn,false,"left");}catch(InvalidOperationException){disappeared=true;}
                        Check(disappeared,"a missing target window cannot receive a click");
                        shown=true;
                    }
                    var typed=engine.Type("Hello 世界",edit,false);
                    typedOutput=typed.Output;
                    var click=engine.Click(btn,false,"left");
                    clickOutput=click.Output;
                    engine.Click(chk,false,"left");
                    tree2=engine.Tree(title,false,8,200,false);
                    list=engine.WindowAction("list",null).Output;
                    try{engine.Click("e999999",false,"left");}catch(InvalidOperationException){stale=true;}
                });
            }catch(Exception ex){
                throw new Exception("computer live engine failed: "+ex.Message+"\nTREE:\n"+tree1+"\nDIFF:\n"+tree2,ex);
            }
            Check(box.Text=="Hello 世界","live ValuePattern writes text into the edit control");
            Check(check.IsChecked==true,"live TogglePattern flips the checkbox");
            await Task.Delay(200);
            Check(status.Text=="Applied:Hello 世界","live button invoke runs the app handler");
            Check(tree1.Contains("Button \"Apply\"")&&tree1.Contains("CheckBox \"Enable option\"")&&tree1.Contains("Edit \"Name box\""),"live control tree exposes WPF controls with names");
            Check(typedOutput.Contains("Hello 世界")&&clickOutput.Contains("Applied:Hello 世界"),"live action results include the updated UI diff");
            Check(stale,"stale element id is rejected with a clear error");
            Check(list.Contains(title),"window list includes the test window");
            Console.WriteLine("OK computer live "+tree1.Split('\n')[0]);
        }finally{try{window.Close();}catch{}}
    }
    static void TestBranch(Store store){
        var id=Guid.NewGuid().ToString("D");
        var project=Guid.NewGuid().ToString("D");
        var original=Path.Combine(store.Root,"original.txt");
        File.WriteAllText(original,"fixture");
        var messages=new object[]{
            new{role="user",text="first",files=new[]{new{name="original.txt",text="fixture"}}},
            new{role="assistant",text="answer",model="Muse-Glimmer",effort="low",completedAt=12345,stats=new{total=2016}},
            new{role="user",text="second"},new{role="assistant",text="answer two"},
            new{role="user",text="later"},new{role="assistant",text="answer three"}
        };
        store.Save(JsonSerializer.SerializeToElement(new{id,title="original",projectId=project,model="model",effort="high",contextLimit=16384,
            messages,summary=new{count=4,text="includes second"},queue=new[]{new{text="queued"}}}));
        store.Organize("chat",id,"rename","renamed");
        store.Change(s=>{s.SetAccess(id,"ask");s.Overrides[id]=new(){["web_fetch"]="deny",["calculate"]="allow"};});
        try{store.Branch(id,2);throw new Exception("forked a question");}catch(InvalidOperationException){}
        var branch=store.Branch(id,1);
        var copy=branch.S("id");
        var reply=store.Read(copy).Get("messages")[1];
        Check(reply.S("model")=="Muse-Glimmer"&&reply.S("effort")=="low"&&reply.N("completedAt")==12345,"saved reply keeps original model, effort and completion time after branching");
        Check(copy!=id&&branch.Get("messages").GetArrayLength()==2&&branch.Get("messages")[1].Get("stats").N("total")==2016&&
            branch.Get("messages")[0].Get("files")[0].S("text")=="fixture"&&branch.S("title")=="分支 · renamed","branch includes selected reply, stats, attachment and visible title");
        Check(branch.S("projectId")==project&&branch.S("model")=="model"&&branch.N("contextLimit")==16384&&branch.S("effort")=="high"&&
            !branch.TryGetProperty("queue",out _)&&!branch.TryGetProperty("summary",out _),"branch keeps workspace and model settings without future summary or queue");
        Check(store.Config.Access[copy]=="ask"&&store.Config.Overrides[copy]["web_fetch"]=="deny"&&!store.Config.Overrides[copy].ContainsKey("calculate"),"branch preserves restrictions without copying one-chat grants");
        var last=store.Branch(id,5);
        Check(last.Get("summary").N("count")==4&&store.Read(id).Get("messages").GetArrayLength()==6&&store.Read(id).Get("queue").GetArrayLength()==1,"branch preserves applicable summary and leaves original unchanged");
        store.Delete(last.S("id"));
        messages[5]=new{role="assistant",text="answer three",contextChanges=new[]{new{kind="manual",count=2}}};
        store.Save(JsonSerializer.SerializeToElement(new{id,projectId=project,messages,summary=new{count=2,messageIndex=5,text="manual after third"}}));
        var before=store.Branch(id,3);
        var after=store.Branch(id,5);
        Check(!before.TryGetProperty("summary",out _)&&after.Get("summary").N("messageIndex")==5&&
            after.Get("messages")[5].Get("contextChanges")[0].S("kind")=="manual","branch cannot inherit later manual compression of earlier turns");
        store.Delete(before.S("id"));
        store.Delete(after.S("id"));
        store.Delete(id);
        var verify=new Store(store.Root);
        Check(!File.Exists(Path.Combine(store.Root,"Chats",id+".json"))&&
            !verify.Config.Labels.ContainsKey(id)&&!verify.Config.Overrides.ContainsKey(id),"permanent deletion removes source snapshot and settings after restart");
        Check(File.ReadAllText(original)=="fixture"&&verify.Read(copy).Get("messages").GetArrayLength()==2,"source file and independent branch survive deletion");
        store.Delete(copy);
    }
    static async Task TestApi(HttpClient client,string key,string displayed){
        var models=await client.GetFromJsonAsync<JsonElement>("v1/models");
        Check(displayed.Length>0&&models.Get("data").Rows().Any(m=>m.S("id")==displayed),"model ID matches public endpoint");
        using var anthropic=new HttpClient{BaseAddress=client.BaseAddress};
        using var noKey=await anthropic.PostAsJsonAsync("v1/messages",new{});
        Check(noKey.StatusCode==HttpStatusCode.Unauthorized&&(await noKey.Content.ReadFromJsonAsync<JsonElement>()).Get("error").S("type")=="authentication_error","Messages rejects missing key");
        anthropic.DefaultRequestHeaders.Add("x-api-key",key);
        anthropic.DefaultRequestHeaders.Add("anthropic-version","2023-06-01");
        Check((await anthropic.GetAsync("v1/models")).IsSuccessStatusCode&&
              (await anthropic.GetAsync("api/native")).StatusCode==HttpStatusCode.Unauthorized,"Anthropic key limited to public routes");
        const string prompt="Reply only with OK.";
        var messages=new[]{new{role="user",content=prompt}};
        var failures=new List<string>();
        foreach(var path in new[]{"chat/completions","responses","messages"})foreach(bool stream in new[]{false,true}){
            var body=new Dictionary<string,object>{{"model",displayed},{"stream",stream},{"chat_template_kwargs",new{enable_thinking=false}}};
            if(path=="responses"){body["input"]=prompt;body["max_output_tokens"]=512;}
            else{body["messages"]=messages;body["max_tokens"]=512;}
            var sender=path=="messages"?anthropic:client;
            var url=path=="messages"&&stream?"v1/messages?beta=true":"v1/"+path;
            using var response=await sender.PostAsJsonAsync(url,body);
            var text=await response.Content.ReadAsStringAsync();
            var label=path+(stream?" stream":" JSON");
            bool valid=response.IsSuccessStatusCode;
            if(valid&&stream){
                Console.WriteLine($"{label}: {response.Content.Headers.ContentType?.MediaType} "+
                    string.Join(", ",text.Split('\n').Where(line=>line.StartsWith("event:")).Select(line=>line.Trim()).Distinct().Take(20)));
                valid=response.Content.Headers.ContentType?.MediaType=="text/event-stream"&&text.Contains("data:")&&
                    text.Contains(path switch{"messages"=>"message_stop","responses"=>"response.completed",_=>"[DONE]"})&&
                    text.Contains(path switch{"messages"=>"content_block_delta","responses"=>"response.output_text.delta",_=>"chat.completion.chunk"});
            }else if(valid){
                using var json=JsonDocument.Parse(text);
                var root=json.RootElement;
                valid=path switch{
                    "messages"=>root.S("type")=="message"&&root.Get("content").Rows().Any(),
                    "responses"=>root.S("object")=="response"&&root.S("status")=="completed"&&root.Get("output").Rows().Any(item=>item.S("type")=="message"),
                    _=>root.Get("choices").Rows().Any(c=>c.Get("message").S("role")=="assistant")
                };
            }
            if(!valid){
                Console.WriteLine($"FAIL {label} {response.StatusCode}");
                failures.Add(label);
            }else Check(true,label);
        }
        Check(failures.Count==0,"local inference endpoints "+string.Join(", ",failures));
    }
    [STAThread] public static int Main(string[] args){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var result=1;
        app.Startup+=async(_,_)=>{
            Shell? shell=null;
            try{
                string folder=Path.GetFullPath(args[0]);
                var store=new Store(Path.Combine(folder,"Test-"+Guid.NewGuid().ToString("N")));
                if(args.Contains("browser-only")){
                    await DesktopTests.Browser(store.Root);
                    result=0;
                    return;
                }
                store.Change(s=>s.Port=Port());
                var downloads=Directory.CreateDirectory(Path.Combine(store.Root,"已选模型 目录")).FullName;
                Check(Shell.ModelFolderPicker(downloads).InitialDirectory==downloads,"model picker opens the configured folder");
                Check(Shell.ModelFolderPicker(Path.Combine(downloads,"missing","models")).InitialDirectory==downloads,"model picker falls back to nearest existing ancestor");
                Check(Shell.ModelFolderPicker(folder).InitialDirectory==folder,"model picker follows changed settings");
                await TestTools(store);
                await TestComputerUse();
                TestUpdateStatus();
                TestProtocolStreaming();
                await WorkspaceTests.Verify(store.Root);
                await ExtraToolTests.Verify(store.Root);
                await GoalTests.Verify(store.Root);
                ConversationTests.Verify(store.Root);
                PersonalTests.Verify(store.Root);
                DesktopTests.Verify(store.Root);
                await ProjectTests.Verify(store.Root);
                TestBranch(store);
                await WebSearchTests.Verify(store.Root);
                if(args.Contains("providers"))await WebSearchTests.Live();
                await Connections.Verify(store);
                await ServiceKeyTests.Verify(store.Root);
                if(args.Contains("keys")){await ServiceKeyTests.Live(store.Root,Port());result=0;return;}
                if(args.Contains("browser"))await DesktopTests.Browser(store.Root);
                if(args.Contains("computer")){await ComputerLiveTest();result=0;return;}
                if(args.Contains("offline")){result=0;return;}
                if(args.Contains("network")){
                    PublicSearch.Diagnostic=Console.WriteLine;
                    var results=await store.Search.Find(Guid.NewGuid().ToString("D"),"OpenCode websearch",store.Config,CancellationToken.None);
                    Check(results.Hits.Count>0,"web search via "+results.Source.Label+" found "+results.Hits.Count);
                    foreach(var h in results.Hits)Console.WriteLine(new Uri(h.Url).Host);
                    var text=await WebTools.Read(WebTools.Address("https://example.org/"),CancellationToken.None);
                    Check(text.Length>0,"read HTTPS page");
                    result=0;return;
                }
                if(args.Contains("context")||args.Contains("choices"))store.Organize("project",Guid.NewGuid().ToString("D"),"create","Prism",new("folder","pine",[store.Root]));
                var privacyId=Guid.NewGuid().ToString();
                if(args.Contains("privacy")){
                    store=new Store(Path.Combine(folder,"WebView-"+Guid.NewGuid().ToString("N")));
                    store.Change(s=>s.Port=Port());
                    store.Save(JsonSerializer.SerializeToElement(new{id=privacyId,title="Sample chat",messages=new[]{new{role="user",text="test question"}}}));
                    store.Organize("chat",privacyId,"archive");
                }
                shell=new Shell(store);
                var appTitle="Prism v"+typeof(Shell).Assembly.GetName().Version!.ToString(3);
                Check(shell.Title==appTitle&&Shell.WindowTitle(" ")==appTitle,"app version available before engine startup");
                Check(Shell.WindowTitle("v0.1.94")==appTitle+" · Engine 0.1.94"&&Shell.WindowTitle("0.1.95")==appTitle+" · Engine 0.1.95","caption follows engine version");
                if(args.Contains("privacy")){shell.ShowActivated=false;shell.ShowInTaskbar=false;shell.Opacity=0;}
                shell.Show();
                var view=(WebView2)shell.Content;
                void CheckFrame(int expected,string message,string? name=null){
                    if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)||SystemParameters.HighContrast)return;
                    var actual=((System.Windows.Media.SolidColorBrush)shell.Background).Color;
                    int applied=actual.R+(actual.G<<8)+(actual.B<<16);
                    var scale=System.Windows.Media.VisualTreeHelper.GetDpi(shell).DpiScaleX;
                    using var bitmap=new System.Drawing.Bitmap((int)(shell.ActualWidth*scale),(int)(shell.ActualHeight*scale));
                    using(var graphics=System.Drawing.Graphics.FromImage(bitmap)){
                        var dc=graphics.GetHdc();
                        try{PrintWindow(new WindowInteropHelper(shell).Handle,dc,2);}
                        finally{graphics.ReleaseHdc(dc);}
                    }
                    bitmap.Save(Path.Combine(folder,(name??("window-"+expected.ToString("x6")))+".png"),System.Drawing.Imaging.ImageFormat.Png);
                    var pixel=bitmap.GetPixel(bitmap.Width/2,(int)(18*scale));
                    int measured=pixel.R+(pixel.G<<8)+(pixel.B<<16);
                    var side=bitmap.GetPixel((int)(68*scale),bitmap.Height*7/10);
                    var sidebar=side.R+(side.G<<8)+(side.B<<16);
                    Console.WriteLine($"frame set={shell.CaptionResult:X8} applied={applied:X6} measured={measured:X6} side={side.B:X2}{side.G:X2}{side.R:X2}");
                    Check(shell.CaptionResult==0&&applied==expected&&measured==expected&&sidebar==expected,message+" COLORREF="+expected.ToString("X6"));
                }
                async Task<string> JS(string script)=>await view.CoreWebView2!.ExecuteScriptAsync(script);
                async Task Wait(string expr,int max=40){
                    for(var j=0;j<max*4;j++){
                        if(view.CoreWebView2!=null&&await JS("!!("+expr+")")=="true")return;
                        await Task.Delay(250);
                    }
                    throw new Exception("Timeout: "+expr+" page "+await JS("document.body.innerText.slice(-500)"));
                }
                async Task Shot(string name){
                    await Task.Delay(220);
                    using var outp=File.Create(Path.Combine(folder,name+".png"));
                    await view.CoreWebView2!.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,outp);
                }
                await Wait("document.querySelector('.sidebar-model:not([data-state=connecting])')",90);
                if(args.Contains("privacy")){
                    await JS("document.querySelector('.sidebar-footer [aria-label=设置]').click()");
                    await Wait("document.querySelector('[aria-label=界面语言]')");
                    await JS("document.querySelector('[aria-label=界面语言]').click()");
                    await Wait("document.querySelector('.choice-menu [role=option]')");
                    await JS("[...document.querySelectorAll('.choice-menu [role=option]')].find(b=>b.innerText==='English').click()");
                    await Wait("document.documentElement.lang==='en'");
                    await JS("[...document.querySelectorAll('.pref-list button')].find(b=>b.innerText==='Archived').click()");
                    await Wait("document.querySelector('.archive-delete')");
                    Check(Words.English,"WebView and native shell use English");
                    await JS("document.querySelector('.archive-delete').click()");
                    await Wait("document.querySelector('dialog[open] .dialog-accept.danger')");
                    Check(store.List().Count==1,"chat exists while confirmation is pending");
                    await JS("document.querySelector('.dialog-accept.danger').click()");
                    await Wait("document.querySelector('.archive-page .pref-empty')");
                    Check(new Store(store.Root).List().Count==0&&!store.Config.Labels.ContainsKey(privacyId),"WebView2 cache cleanup and permanent archive removal");
                    await JS("location.reload()");
                    await Wait("document.querySelector('.sidebar-model')&&document.documentElement.lang==='en'");
                    Check(await JS("document.documentElement.lang==='en'")=="true","language survives cache cleanup and reload");
                    result=0;return;
                }
                Check(await JS("document.querySelector('.context-project')?.innerText==='不指定工作区'&&!document.querySelector('.local-device,nav .service,nav [aria-label=授权设置]')")=="true","workspace fallback and simplified sidebar");
                Check(shell.Title==appTitle||shell.Title.StartsWith(appTitle+" · Engine "),"Prism window, private backend and public API");
                var area=System.Windows.Forms.Screen.PrimaryScreen!.WorkingArea;
                var point=new System.Drawing.Point(area.Right-50,area.Bottom+10);
                var negative=TrayPopup.Location(new(-1920,0,1920,1040),new(-1910,2),188,171,11);
                Check(negative.X>=-1931&&negative.Y>=-11,"tray constrained at top left of secondary display");
                async Task ProbeTray(bool dark,int index,string command){
                    string action="";
                    var popup=new TrayPopup(dark,item=>{action=item;if(item=="settings"||item=="new")shell.TrayAction(item);});
                    popup.Open(point);
                    await Task.Delay(300);
                    Check(popup.IsVisible,"tray window visible");
                    var items=popup.Options.Children.OfType<System.Windows.Controls.Button>().ToArray();
                    Check(string.Join("|",items.Select(b=>b.Tag))=="new|open|settings|quit","exactly four tray commands");
                    var capture=new System.Windows.Media.Imaging.RenderTargetBitmap((int)popup.ActualWidth,(int)popup.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                    capture.Render(popup);
                    var png=new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(capture));
                    using(var f=File.Create(Path.Combine(folder,dark?"tray-dark.png":"tray.png")))png.Save(f);
                    items[index].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,items[index]));
                    Check(!popup.IsVisible&&action==command,"tray command "+command);
                }
                await ProbeTray(true,0,"new");
                await ProbeTray(false,2,"settings");
                await Wait("document.querySelector('.preferences')");
                await JS("document.querySelector('.back').click()");
                await Wait("!document.querySelector('.preferences')");
                var tray=new TrayPopup(false,_=>{});
                tray.Open(point);
                await Task.Delay(160);
                shell.Activate();
                await Task.Delay(160);
                Check(!tray.IsVisible,"tray dismissed on focus loss");
                await Shot("welcome");
                if(args.Contains("choices")){
                    await JS("document.querySelector('button.context-project').click()");
                    await Wait("document.activeElement===document.querySelector('.workspace-picker input')");
                    await Shot("workspace-picker");
                    await JS("document.querySelector('.workspace-options button:last-child').click()");
                    await Wait("document.querySelector('.context-project')?.innerText==='Prism'");
                    await JS("document.querySelector('button.context-project').click()");
                    await Wait("document.querySelector('.workspace-options')");
                    await JS("document.querySelector('.workspace-options button:first-child').click()");
                    await Wait("document.querySelector('.context-project')?.innerText==='不指定工作区'");
                    Check(true,"new conversations can set and clear the workspace");
                }
                await JS("document.querySelector('.group-title .choice-icon').click()");
                await Wait("document.querySelectorAll('.choice-menu [role=option]').length===4");
                await Shot("workspace-sort");
                await JS("document.querySelector('.choice-menu [aria-selected=true]').click()");
                await JS("document.querySelector('.group-title [aria-label=新建工作区]').click()");
                await Wait("document.querySelectorAll('dialog[open] .workspace-palette button').length===30");
                await Shot("workspace-new");
                await JS("document.querySelector('dialog .dialog-cancel').click()");
                await Wait("!document.querySelector('dialog')");
                await JS("document.querySelector('nav button[aria-label=搜索对话]').click()");
                await Wait("document.activeElement===document.querySelector('.sidebar .search-field input')");
                Check(await JS("document.querySelector('.sidebar .search-field').getBoundingClientRect().height===32&&getComputedStyle(document.activeElement).outlineStyle==='none'")=="true","compact chat search, single border");
                await Shot("chat-search");
                await JS("document.activeElement.blur()");
                await Shot("chat-search-idle");
                await JS("document.querySelector('nav button[aria-label=搜索对话]').click()");
                await JS("document.querySelector('nav button[aria-label=设置]').click()");
                await Wait("document.querySelector('.pref-scroll h1')?.innerText==='常规'");
                Check(await JS("getComputedStyle(document.querySelector('main')).visibility==='hidden'")=="true","chat hidden while in settings");
                await Shot("settings");
                Check(await JS("getComputedStyle(document.querySelector('.pref-list h3')).fontWeight==='400'")=="true","regular weight sidebar groups");
                Check(await JS("document.querySelector('.pref-version')?.innerText==='"+appTitle.Replace(" v"," ")+"'")=="true","settings and title show the same app version");
                await JS("document.querySelector('[aria-label=搜索设置]').focus()");
                await Shot("settings-search");
                async Task ChangeTheme(int item,string name,int expected){
                    await JS("document.querySelector('button[aria-label=主题]').click()");
                    await Wait("document.querySelector('.choice-menu')");
                    await JS($"document.querySelectorAll('.choice-menu [role=option]')[{item}].click()");
                    await Wait($"document.documentElement.dataset.theme==='{name}'&&!document.querySelector('.choice-menu')");
                    await Task.Delay(200);
                    CheckFrame(expected,"caption matches "+name+" sidebar");
                }
                await ChangeTheme(2,"dark",0x1b1817);
                await JS("document.querySelector('.back').click()");
                await Wait("!document.querySelector('.preferences')");
                await JS("document.querySelector('.group-title [aria-label=新建工作区]').click()");
                await Wait("document.querySelector('dialog[open]')");
                await Task.Delay(300);
                CheckFrame(0x16100f,"caption follows dark dimmed sidebar");
                await JS("document.querySelector('dialog .dialog-cancel').click()");
                await Wait("!document.querySelector('dialog')");
                await JS("document.querySelector('nav button[aria-label=设置]').click()");
                await Wait("document.querySelector('.pref-scroll h1')?.innerText==='常规'");
                await ChangeTheme(1,"light",0xf9f7f6);
                await JS("document.querySelector('button[aria-label=发送消息]').click()");
                await Wait("document.querySelector('.choice-menu [aria-selected=true] svg')");
                Check(await JS("document.querySelectorAll('.choice-menu [role=option]').length===2")=="true","custom dropdown renders both shortcuts");
                await Shot("dropdown");
                await JS("document.querySelector('.choice-menu [role=option]:last-child').click()");
                await Wait("!document.querySelector('.choice-menu')&&document.querySelector('button[aria-label=发送消息]').innerText.includes('Ctrl')");
                await JS("document.querySelector('button[aria-label=默认思考强度]').click()");
                await Wait("document.querySelectorAll('.choice-menu [role=option]').length===5");
                await JS("document.querySelector('.choice-menu [role=option]:nth-child(2)').click()");
                await Wait("!document.querySelector('.choice-menu')");
                await JS("document.querySelector('button[aria-label=默认思考强度]').click()");
                await Wait("document.querySelector('.choice-menu [aria-selected=true]')?.innerText==='低'");
                await Shot("dropdown-effort");
                await JS("document.querySelector('.choice-menu [role=option]').click()");
                await Wait("!document.querySelector('.choice-menu')");
                await JS("document.querySelector('.back').click()");
                await Wait("!document.querySelector('.preferences')");
                await JS("document.querySelector('.access').click()");
                await Wait("document.querySelector('.access-list .full[aria-checked=true]')");
                await Shot("access");
                await JS("document.querySelector('.access-list .auto').click()");
                await Wait("document.querySelector('.controls .access.auto')");
                await JS("document.querySelector('.access').click()");
                await Wait("document.querySelector('.access-list .auto[aria-checked=true]')");
                await JS("document.querySelector('.access-list .full').click()");
                await Wait("document.querySelector('.controls .access.full')");
                await JS("document.querySelector('.pick').click()");
                await Wait("document.querySelector('.model-list')");
                Check(await JS("!document.querySelector('.model-detail')")=="true","model selector opens without a submenu");
                if(args.Contains("live")){
                    await Wait("document.querySelectorAll('.quick-model').length===5");
                    await Wait("document.querySelectorAll('.quick-model img.model-logo').length===5&&Array.from(document.querySelectorAll('.quick-model img')).every(img=>img.complete&&img.naturalWidth>0)");
                    Check(true,"five local model icons resolved");
                    Check(await JS("document.querySelector('.model-list [aria-selected=true]')?.innerText==='本地'&&!document.querySelector('.model-loaded')")=="true","installed models start unloaded");
                    await Shot("model-picker");
                    await JS("document.querySelector('.model-list [role=tab]:last-child').click()");
                    await Wait("document.querySelector('.model-options p')?.innerText==='暂无自定义模型'");
                    await Shot("model-custom");
                    await JS("document.querySelector('.model-list [role=tab]:first-child').click()");
                    await Wait("document.querySelectorAll('.quick-model').length===5");
                    await JS("document.querySelector('.quick-model[aria-checked=true]').dispatchEvent(new MouseEvent('mouseover',{bubbles:true}))");
                    await Wait("document.querySelectorAll('.strength button').length===5");
                    await Shot("dropdown-chat");
                }
                await JS("document.querySelector('.pick').click()");
                await Wait("!document.querySelector('.model-list')");
                await JS("window.dispatchEvent(new KeyboardEvent('keydown',{key:'r',ctrlKey:true}))");
                await Wait("document.querySelector('.toast')?.innerText.includes('已刷新')");
                Check(true,"Ctrl+R refreshes in place");
                await JS("document.querySelector('.toast').click()");
                await JS("document.querySelector('nav button[aria-label=模型]').click()");
                await Wait("document.querySelector('.modelhead')");
                if(args.Contains("live"))await Wait("document.querySelector('.model-row .model-name [data-brand=muse]')");
                await Shot("models");
                if(args.Contains("choices")){
                    async Task PickLocal(string label){
                        await JS("document.querySelector('.model-name .choice').click()");
                        await Wait("document.querySelector('.choice-menu')");
                        await JS("Array.from(document.querySelectorAll('.choice-menu [role=option]')).find(x=>x.innerText.includes('"+label+"')).click()");
                        await Wait("document.querySelector('.model-name .choice').innerText.includes('"+label+"')");
                    }
                    await PickLocal("Qwen4-35B");
                    await Wait("document.querySelector('.model-row').innerText.includes('LOOP')");
                    await Shot("qwen-load");
                    await PickLocal("Muse-Glimmer");
                    await JS("document.querySelector('.modelhead .plain[aria-pressed]').click()");
                    await Wait("document.querySelector('.expert-settings')");
                    await Shot("expert");
                    await JS("document.querySelector('.expert-settings [aria-label=默认思考强度]').click()");
                    await Wait("document.querySelector('.choice-menu')");
                    await JS("Array.from(document.querySelectorAll('.choice-menu [role=option]')).find(x=>x.innerText==='低').click()");
                    await Wait("document.querySelector('.expert-settings [aria-label=默认思考强度]').innerText==='低'");
                    await JS("document.querySelector('.resources button:first-child').click()");
                    await Wait("document.querySelector('.resources button:first-child[aria-pressed=true]')");
                    await JS("document.querySelector('.modelhead .plain[aria-pressed]').click()");
                }
                var client=new HttpClient{BaseAddress=new Uri("http://127.0.0.1:"+store.Config.Port+"/")};
                Check((await client.GetAsync("v1/models")).StatusCode==HttpStatusCode.Unauthorized,"API needs a key");
                client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",store.Config.Secret("service"));
                Check((await client.GetAsync("api/native")).StatusCode==HttpStatusCode.NotFound,"no management on API port");
                Check((await client.GetAsync("api/monitor")).StatusCode==HttpStatusCode.NotFound,"monitor is private");
                Check((await client.GetAsync("v1/models")).IsSuccessStatusCode,"own encrypted API key");
                if(args.Contains("live")){
                    await Wait("document.querySelector('.model-row .model-name [data-brand=muse]')");
                    if(args.Contains("choices")){
                        await JS("document.querySelector('.model-row:has([data-brand=muse]) .load-context .choice').click()");
                        await Wait("document.querySelector('.choice-menu')");
                        await Shot("model-context");
                        await JS("Array.from(document.querySelectorAll('.choice-menu [role=option]')).find(x=>x.innerText==='64K').click()");
                        await Wait("document.querySelector('.model-row:has([data-brand=muse]) .load-context .choice')?.innerText==='64K'");
                    }
                    await JS("Array.from(document.querySelectorAll('.model-row')).find(row=>row.innerText.includes('Glimmer')).querySelector('.small').click()");
                    await Wait("document.querySelector('.model-row .green')",150);
                    await Shot("loaded-settings");
                    await JS("document.querySelector('.back').click()");
                    await Wait("document.querySelector('.send[aria-label=发送]')");
                    Check(await JS("document.querySelector('.sidebar-footer .sidebar-model[data-state=ready] .model-logo')?.dataset.brand==='muse'&&document.querySelector('.sidebar-model-name').innerText.includes('Glimmer')")=="true","sidebar shows loaded model and matching logo");
                    await JS("document.querySelector('.toast')?.click()");
                    await Task.Delay(300);
                    CheckFrame(0xf9f7f6,"chat and title match the sidebar","title-chat");
                    await JS("document.querySelector('.pick').click()");
                    await Wait("document.querySelector('.quick-model[aria-checked=true] .model-loaded')");
                    Check(await JS("document.querySelectorAll('.model-loaded').length===1&&document.querySelector('.model-loaded').closest('button').innerText.includes('Glimmer')")=="true","only the loaded Muse-Glimmer has a green dot");
                    Check(shell.Title.StartsWith(appTitle+" · Engine ")&&shell.Title.Length>appTitle.Length+10,"live engine version in caption: "+shell.Title);
                    await JS("document.querySelector('.toast')?.click()");
                    await Task.Delay(300);
                    CheckFrame(0xf9f7f6,"model picker with native title","title-model");
                    await Shot("model-loaded");
                    await JS("document.querySelector('.model-loaded').dispatchEvent(new PointerEvent('pointerover',{bubbles:true}))");
                    await Wait("document.querySelector('.action-tooltip')?.innerText==='已加载'");
                    await Task.Delay(150);
                    await Shot("model-loaded-hint");
                    await JS("document.querySelector('.pick').click()");
                    await Wait("!document.querySelector('.model-list,.action-tooltip')");
                    if(args.Contains("picker")){result=0;return;}
                    var composeTop=await JS("document.querySelector('.composer').getBoundingClientRect().top");
                    if(args.Contains("choices")){
                        await JS("document.querySelector('.usage').click()");
                        await Wait("document.querySelector('.context-card')?.innerText.includes('65,536')");
                        Check(true,"loaded model reports a 64K context window");
                        await Shot("loaded-context");
                        await JS("(()=>{const e=document.querySelector('.context-card input');Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,Array.from(document.querySelectorAll('.context-dots i')).findIndex(i=>i.dataset.tokens==='32768'));e.dispatchEvent(new Event('input',{bubbles:true}))})()");
                        await Wait("document.querySelector('.context-card')?.innerText.includes('32,768')");
                        await Shot("chat-window");
                        await JS("document.querySelector('.usage').click();document.querySelector('button.context-project').click()");
                        await Wait("document.querySelector('.workspace-options')");
                        await JS("document.querySelector('.workspace-options button:last-child').click()");
                        await Wait("document.querySelector('.context-project')?.innerText==='Prism'");
                    }
                    if(args.Contains("context")&&!args.Contains("choices")){
                        await JS("document.querySelector('.project-row .project-add').click()");
                        await Wait("document.querySelector('.context-project')?.innerText==='Prism'");
                    }
                    await JS("const box=document.querySelector('textarea'); Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(box,'请只用中文回复一句问候。');box.dispatchEvent(new Event('input',{bubbles:true}))");
                    await Wait("document.querySelector('.send:not(:disabled)')");
                    await JS("document.querySelector('.send').click()");
                    await Wait("document.querySelector('.reply footer')",155);
                    if(args.Contains("choices"))Check(await JS("document.querySelector('span.context-project')?.innerText==='Prism'&&!document.querySelector('button.context-project')")=="true","workspace locked after first message");
                    Check(await JS("document.querySelector('.composer').getBoundingClientRect().top")==composeTop,"composer stays at bottom across first turn");
                    await Wait("document.querySelector('.turn-trigger,.turn-time')?.innerText.includes('用时')");
                    await Shot("chat");
                    await JS("document.querySelector('.reply footer .glyph').dispatchEvent(new PointerEvent('pointerover',{bubbles:true}))");
                    await Wait("document.querySelector('.action-tooltip')?.innerText==='复制 Markdown'");
                    await Task.Delay(200);
                    await Shot("reply-tooltip");
                    await JS("document.querySelector('.reply footer .glyph').dispatchEvent(new PointerEvent('pointerout',{bubbles:true}))");
                    await Wait("!document.querySelector('.action-tooltip')");
                    Check(await JS("document.querySelector('.reply .prose')?.innerText.length > 0")== "true","real streamed reply");
                    Check(await JS("document.querySelector('.reply .error')===null")=="true","no chat errors");
                    Check(store.List().Count==1,"conversation saved");
                    if(args.Contains("search")){
                        await JS("const input=document.querySelector('textarea');Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(input,'调用一次 web_search 工具，搜索 OpenCode websearch 。用一句中文概括结果并标注来源，不要调用其他工具。');input.dispatchEvent(new Event('input',{bubbles:true}))");
                        await Wait("document.querySelector('.send:not(:disabled)')");
                        await JS("document.querySelector('.send').click()");
                        await Wait("document.querySelector('.permission')||document.querySelectorAll('.reply footer').length===2",130);
                        Check(await JS("document.querySelector('.permission')===null")=="true","search without approval");
                        Check(await JS("document.querySelector('.reply .references')!==null && !document.querySelector('.reply .error')")=="true","automatic search passed to model");
                        await Wait("document.querySelector('.reply:last-child .turn-trigger[aria-expanded=false]')?.innerText.includes('用时')");
                        await Shot("chat-summary");
                        await JS("document.querySelector('.reply:last-child .turn-trigger').click()");
                        await Wait("document.querySelector('.turn-details .step')");
                        await JS("document.querySelector('.turn-details .step').scrollIntoView({block:'center'})");
                        await Wait("document.querySelector('.turn-details .step summary')?.innerText.includes('条结果')");
                        Console.WriteLine("tool record "+await JS("document.querySelector('.turn-details .step summary').innerText"));
                        await Shot("chat-steps");
                        await JS("document.querySelector('.reply:last-child .turn-trigger').click()");
                        await Wait("!document.querySelector('.turn-details')");
                        Check(true,"timed disclosure shows search steps and collapses again");
                        await JS("document.querySelector('.reply .references').click()");
                        await Wait("document.querySelector('.source')");
                        await Shot("sources");
                    }
                }
                if(args.Contains("context")&&args.Contains("live")){
                    await JS("document.querySelector('.source-back')?.click()");
                    async Task Next(string prompt){
                        int before=int.Parse(await JS("document.querySelectorAll('.reply footer').length"));
                        await JS("(()=>{const e=document.querySelector('.composer textarea');e.focus();Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(e,"+JsonSerializer.Serialize(prompt)+");e.dispatchEvent(new Event('input',{bubbles:true}))})()");
                        await Wait("document.querySelector('.send[aria-label=发送]:enabled')");
                        await JS("document.querySelector('.send').click()");
                        await Wait("document.querySelectorAll('.reply footer').length>"+before,150);
                        await Wait("!document.querySelector('.reply-failed')&&document.querySelector('.usage').innerText.includes('%')");
                    }
                    await Next("用三句话说明三棱镜是如何让白光分成不同颜色的。无需联网。");
                    await JS("document.querySelector('.usage').click()");
                    await Wait("document.querySelector('.context-card .output span')?.innerText!=='—'&&document.querySelector('.context-actions button:enabled')");
                    if(args.Contains("choices"))Check(await JS("document.querySelector('.context-card').innerText.includes('32,768')")=="true","local context limit 32K on 64K instance");
                    await Shot("context");
                    await JS("document.querySelector('.context-actions button').click()");
                    await Wait("document.querySelector('dialog[open] .dialog-accept')");
                    await JS("document.querySelector('.dialog-accept').click()");
                    await Wait("document.querySelector('.toast')?.innerText.includes('已压缩')",150);
                    Check(true,"local context compression");
                    await Next("还有什么日常例子？请举一个。");
                    await JS("document.querySelectorAll('.turn-rail button')[1].dispatchEvent(new MouseEvent('mouseover',{bubbles:true}))");
                    await Wait("document.querySelector('.turn-peek strong')?.innerText.length>0");
                    await Shot("turn-preview");
                    await JS("document.querySelectorAll('.turn-rail button')[1].click()");
                    await Wait("!document.querySelector('.turn-peek')");
                    await JS("document.querySelector('.usage').click()");
                    await Wait("document.querySelector('.context-card details')");
                    await JS("document.querySelector('.context-card details').open=true");
                    await Shot("context-compact");
                    await JS("document.querySelector('.context-actions button:last-child').click()");
                    await Wait("document.querySelector('.toast')?.innerText.includes('完整记录')");
                    Check(await JS("document.querySelectorAll('.turn-rail button').length===document.querySelectorAll('.reply').length")=="true","complete transcript after summary and restore");
                    await JS("document.querySelector('.reply:last-child .turn-trigger')?.click()");
                    Check(await JS("Array.from(document.querySelectorAll('.reason>div')).every(e=>parseFloat(getComputedStyle(e).lineHeight)<20&&!e.innerText.includes('\\n\\n'))")=="true","compact reasoning line height");
                    await JS("document.querySelector('.reply:last-child .turn-trigger[aria-expanded=true]')?.click()");
                }
                if(args.Contains("auto")){
                    await JS("document.querySelector('nav button[aria-label=设置]').click()");
                    await Wait("document.querySelector('.compaction-row')");
                    await JS("(()=>{const e=document.querySelector('input[aria-label=自动压缩触发比例]');Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,'10');e.dispatchEvent(new Event('input',{bubbles:true}))})()");
                    await Wait("document.querySelector('.compaction-row').innerText.includes('10%')");
                    await JS("document.querySelector('.back').click()");
                    await JS("document.querySelector('.usage').click()");
                    await Wait("document.querySelector('.context-card input')");
                    await JS("(()=>{const e=document.querySelector('.context-card input');Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,'0');e.dispatchEvent(new Event('input',{bubbles:true}))})()");
                    await Wait("document.querySelector('.context-card')?.innerText.includes('4,096')");
                    await JS("document.querySelector('.usage').click()");
                    await JS("(()=>{const e=document.querySelector('textarea');Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(e,'只回复「好」。');e.dispatchEvent(new Event('input',{bubbles:true}))})()");
                    await Wait("document.querySelector('.send[aria-label=发送]:enabled')");
                    await JS("document.querySelector('.send').click()");
                    await Wait("document.querySelectorAll('.reply footer').length>=4&&!document.querySelector('.send.stop')",160);
                    await JS("document.querySelector('.usage').click()");
                    await Wait("document.querySelector('.context-card details')");
                    Check(await JS("document.querySelectorAll('.user-reply').length===4&&document.querySelector('.context-card summary').innerText.includes('2 轮')")=="true","automatic summary retained all original messages and the latest round");
                    var saved=store.Read(store.List()[0].Id);
                    var usage=saved.Get("messages").Rows().Last().Get("stats").Get("context");
                    Check(usage.N("limit")==4096&&usage.N("used")>0&&usage.N("used")<=4096,"actual token count within 4K cap: "+usage.N("used"));
                    await Shot("auto-context");
                    await JS("document.querySelector('.usage').click()");
                }
                if(args.Contains("queue")){
                    await JS("document.querySelector('.source-back')?.click()");
                    async Task Input(string value){
                        await JS("(()=>{const e=document.querySelector('.composer textarea');e.focus();Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(e,"+JsonSerializer.Serialize(value)+");e.dispatchEvent(new Event('input',{bubbles:true}))})()");
                    }
                    await Input("/");
                    await Wait("document.querySelector('.commands')");
                    await Shot("commands");
                    await Input("请介绍彩虹的形成原理，分成三段，不需要联网。");
                    await Wait("document.querySelector('.send[aria-label=发送]:enabled')");
                    await JS("document.querySelector('.send').click()");
                    foreach(var (n,prompt) in new[]{(1,"给一个生活中的例子"),(2,"再解释一下色散"),(3,"最后用一句话总结")}){
                        await Input(prompt);
                        await Wait("document.querySelector('.send[aria-label=加入队列]:enabled')",5);
                        await JS("document.querySelector('.send[aria-label=加入队列]').click()");
                        await Wait($"document.querySelectorAll('.queued').length==={n}",5);
                        if(n!=2)await Shot(n==1?"queue-single":"queue");
                    }
                    await JS("document.querySelector('.thread').scrollTop=0");
                    await Wait("document.querySelector('.jump.working span')");
                    await Shot("scroll-running");
                    await JS("document.querySelector('.send.stop').click()");
                    await Wait("document.querySelector('.queue-paused')");
                    await Wait("document.querySelector('.jump:not(.working)')");
                    await Shot("scroll-finished");
                    await JS("document.querySelector('.jump').click()");
                    await Wait("!document.querySelector('.jump')");
                    Check(await JS("document.querySelectorAll('.queued').length===3")=="true","stop pauses queue and preserves all messages");
                    await JS("document.querySelector('.conversation .row-menu').click()");
                    await Wait("document.querySelectorAll('.history-menu button').length===4");
                    await Shot("conversation-menu");
                    await JS("document.querySelector('.history-menu button').click()");
                    await Wait("document.querySelector('.dialog-name')");
                    await Shot("rename");
                    await JS("document.querySelector('.dialog-cancel').click()");
                    await Wait("!document.querySelector('dialog')");
                }
                await JS("document.querySelector('nav button[aria-label=监控]').click()");
                await Wait("document.querySelectorAll('.telemetry').length===8",45);
                await Wait("!document.querySelectorAll('.telemetry')[6].querySelector('.meter-value').innerText.includes('—')",30);
                Check(await JS("document.querySelectorAll('.telemetry')[1].innerText.includes('4070')||document.querySelectorAll('.telemetry')[1].innerText.includes('GPU')")=="true","GPU and CPU readings");
                if(args.Contains("live"))await Wait("document.querySelector('.request-scroll td')",35);
                await Shot("monitor");
                Check(await JS("document.querySelectorAll('.monitor header button').length===1&&!!document.querySelector('.model-cache')&&!!document.querySelector('.energy')")=="true","single detailed monitor view");
                await Wait("document.querySelectorAll('.monitor .trend').length===9");
                for(int i=0;i<9;i++){
                    await JS("(()=>{const graph=document.querySelectorAll('.trend')["+i+"]; const r=graph.getBoundingClientRect();graph.dispatchEvent(new PointerEvent('pointermove',{bubbles:true,clientX:r.left+r.width*.63}))})()");
                    await Wait("document.querySelectorAll('.trend')["+i+"].querySelector('[role=tooltip]')?.innerText.length>0");
                    if(i==6)await Shot("monitor-hover");
                    await JS("document.querySelectorAll('.trend')["+i+"].dispatchEvent(new PointerEvent('pointerout',{bubbles:true}))");
                    await Wait("!document.querySelector('.trend [role=tooltip]')");
                }
                Check(true,"all nine charts show and dismiss sample tooltips");
                await JS("document.querySelector('.meter-scroll').scrollTop=9999");
                await Shot("monitor-detail");
                await JS("document.querySelector('.monitor [aria-label=返回对话]').click()");
                await Wait("!document.querySelector('.monitor')");
                await JS("document.querySelector('nav button[aria-label=设置]').click()");
                await Wait("document.querySelector('.pref-list')");
                await JS("Array.from(document.querySelectorAll('.pref-list button')).find(x=>x.innerText==='工具与授权').click()");
                await Wait("document.querySelector('.pref-scroll h1')?.innerText==='工具与授权'");
                await Shot("tools");
                foreach(var (label,name) in new[]{("联网搜索","network"),("本地 API","api"),("模型库","catalog"),("引擎与更新","update")}){
                    await JS($"Array.from(document.querySelectorAll('.pref-list button')).find(x=>x.innerText==='{label}').click()");
                    await Wait($"document.querySelector('.pref-scroll h1')?.innerText==='{label}'");
                    if(name=="update"){
                        await Wait("document.querySelector('.engine-group,.engine-total')&&!document.querySelector('.engine-total .spin')",80);
                        if(args.Contains("live")){
                            Check(await JS("document.querySelectorAll('.engine-version').length>=5&&document.querySelectorAll('.engine-default').length>=5")=="true","all installed engines grouped with family defaults");
                        }
                    }
                    await Shot(name);
                    if(name=="api"){
                        await JS("document.querySelector('.api-protocol button:last-child').click()");
                        await Wait("document.querySelector('.api-protocol').closest('.pref-group').querySelector('.pref-field .grow small')?.innerText==='http://127.0.0.1:"+store.Config.Port+"'");
                        await Shot("api-anthropic");
                        if(args.Contains("protocols")){
                            await Wait("document.querySelector('.api-model-id')");
                            var apiId=JsonSerializer.Deserialize<string>(await JS("document.querySelector('.api-model-id').innerText"))!;
                            await TestApi(client,store.Config.Secret("service"),apiId);
                            await Connections.Live(store,client,apiId);
                        }
                        await JS("document.querySelector('.api-protocol button:first-child').click()");
                        await JS("document.querySelector('button[aria-label=允许局域网访问]').click()");
                        await Wait("document.querySelector('.pref-scroll [aria-label=允许局域网访问]').getAttribute('aria-checked')==='true'");
                        await JS("Array.from(document.querySelectorAll('.pref-content button')).find(x=>x.innerText==='应用服务设置').click()");
                        await Wait("document.querySelector('dialog[open] .dialog-warning')");
                        await Shot("confirm-network");
                        CheckFrame(0xe4e1df,"caption follows dimmed sidebar");
                        await JS("document.querySelector('.dialog-cancel').click()");
                        await Wait("!document.querySelector('dialog')");
                        await Task.Delay(150);
                        CheckFrame(0xf9f7f6,"caption restored after cancel");
                        Check(!store.Config.Lan,"cancel leaves API private");
                    }
                    if(name=="catalog"){
                        await Wait("document.querySelector('.family-button')");
                        if(args.Contains("choices")){
                            await JS("Array.from(document.querySelectorAll('.family-button')).find(b=>b.textContent.includes('Qwen3.6-35B-A3B')).click()");
                            await Wait("document.querySelectorAll('.quant-group').length===2");
                            Check(await JS("document.querySelectorAll('.variant').length===7&&Array.from(document.querySelectorAll('.quant-group')).some(g=>g.textContent.includes('Ornith')&&g.querySelectorAll('.variant').length===4)")=="true","Ornith versions grouped under Qwen3.6");
                            await Shot("qwen36");
                            await JS("document.querySelector('.family-button[aria-expanded=true]').click()");
                            await Wait("!document.querySelector('.quant-group')");
                            var pointJson=await JS("(()=>{const row=document.querySelectorAll('.family-button')[2];const r=row.getBoundingClientRect();return {type:'mouseMoved',x:r.left+r.width/2,y:r.top+r.height/2}})()");
                            await view.CoreWebView2!.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",pointJson);
                            await Wait("document.querySelectorAll('.family-button')[2].matches(':hover')");
                            await Shot("catalog-hover");
                            await view.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent","{\"type\":\"mouseMoved\",\"x\":2,\"y\":2}");
                        }
                        await JS("Array.from(document.querySelectorAll('.family-button')).find(b=>b.textContent.includes('Qwen3.8-Flash-Next')).click()");
                        await Wait("document.querySelector('.variant button')");
                        Check(await JS("document.querySelectorAll('.quant-group').length===6 && document.querySelector('.variant').innerText.includes('37.6 GB')")=="true","Qwen variants split by source with combined memory");
                        await Shot("catalog-versions");
                        await JS("document.querySelector('.quant-toggle').click()");
                        Check(await JS("!document.querySelector('.quant-group')?.querySelector('.variant')&&document.querySelectorAll('.quant-group .variant').length>0&&document.querySelector('.quant-toggle .source-installed')?.innerText.includes('1')")=="true","independent quantization source folding");
                        await Shot("catalog-folded");
                        await JS("document.querySelector('.quant-toggle').click()");
                        await Wait("document.querySelector('.quant-group .variant')?.innerText.includes('37.6 GB')");
                        await JS("document.querySelector('.variant button').click()");
                        await Wait("document.querySelector('dialog[open] dl')");
                        await Shot("confirm-download");
                        await JS("document.querySelector('.dialog-x').click()");
                        await Wait("!document.querySelector('dialog')");
                        Check(await JS("document.querySelector('.pref-scroll .job')===null")=="true","close does not start download");
                    }
                }
                await JS("document.querySelector('.back').click()");
                await Wait("!document.querySelector('.preferences')");
                Check(true,"tool settings open");
                result=0;
            }catch(Exception ex){Console.Error.WriteLine(ex);}
            finally{if(shell!=null){shell.SessionEnding=true;shell.Close();}app.Shutdown();}
        };
        app.Run();return result;
    }
}
