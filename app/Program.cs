global using System.IO;
global using System.Net.Http;
global using System.Windows;
global using System.Windows.Media;
global using static Prism.Words;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Text.Json;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace Prism;

internal static class Words {
    public static volatile bool English;
    public static string T(string zh,string en)=>English?en:zh;
}

internal static class Program {
    [STAThread]
    public static void Main(){
        // The old tray, backend and single-instance mutex must be gone before relaunch.
        if(!Run())return;
        try{
            using var next=Process.Start(new ProcessStartInfo(Environment.ProcessPath!){
                UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory
            });
        }catch(Exception e){
            MessageBox.Show(e.Message,T("无法自动重启，请重新打开 Prism","Restart failed. Open Prism again."),MessageBoxButton.OK,MessageBoxImage.Error);
        }
    }
    static bool Run(){
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Prism.Workspace.Show");
        using var mutex=new Mutex(true,@"Local\Prism.Workspace",out bool first);
        if(!first){show.Set();return false;}
        try{
            var app=new Application();
            var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Prism","Workspace");
            var window=new Shell(new Store(folder));
            void Show(){
                if(!window.IsVisible)window.Show();
                if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
                window.Activate();
            }
            var registration=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>window.Dispatcher.InvokeAsync(Show),null,-1,false);
            using var icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            using var tray=new Forms.NotifyIcon{Text="Prism",Icon=icon,Visible=icon!=null};
            bool exiting=false;
            TrayPopup? popup=null;
            void Choose(string item){
                if(item=="quit"){
                    exiting=true;
                    try{window.Close();}finally{exiting=false;}
                    return;
                }
                Show();
                if(item!="open")window.TrayAction(item);
            }
            tray.DoubleClick+=(_,_)=>Show();
            tray.MouseUp+=(_,e)=>{
                if(e.Button!=Forms.MouseButtons.Right)return;
                var cursor=Forms.Cursor.Position;
                window.Dispatcher.InvokeAsync(()=>{
                    popup?.Close();
                    var current=new TrayPopup(window.DarkFrame,Choose);
                    popup=current;
                    current.Closed+=(_,_)=>{if(popup==current)popup=null;};
                    current.Open(cursor);
                });
            };
            window.Closed+=(_,_)=>popup?.Close();
            app.SessionEnding+=(_,_)=>{exiting=true;window.SessionEnding=true;};
            window.Closing+=(_,e)=>{
                if(exiting||window.ExitApproved||!tray.Visible||!window.InitializedView)return;
                e.Cancel=true;
                window.Hide();
            };
            window.ShouldExit=()=>exiting||!tray.Visible||!window.InitializedView;
            try{app.Run(window);}finally{tray.Visible=false;registration.Unregister(null);}
            return window.RestartRequested&&!window.SessionEnding;
        }catch(Exception e){MessageBox.Show(e.Message,T("Prism 启动失败","Prism failed to start"),MessageBoxButton.OK,MessageBoxImage.Error);return false;}
        finally{mutex.ReleaseMutex();}
    }
}

internal sealed class Shell : Window {
    const string Page="https://prism.local/index.html";
    static readonly string AppTitle="Prism v"+typeof(Shell).Assembly.GetName().Version!.ToString(3);
    internal static string WindowTitle(string engine){
        var version=engine.Trim().TrimStart('v','V');
        return version.Length==0?AppTitle:AppTitle+" · Engine "+version;
    }
    internal static OpenFolderDialog ModelFolderPicker(string current){
        var picker=new OpenFolderDialog{Title=T("选择新模型的下载位置","Choose download folder"),AddToRecent=false};
        if(!Path.IsPathFullyQualified(current))return picker;
        var folder=new DirectoryInfo(current);
        while(folder!=null&&!folder.Exists)folder=folder.Parent;
        if(folder!=null)picker.InitialDirectory=folder.FullName;
        return picker;
    }
    readonly Store store;
    readonly Backend backend=new();
    readonly WebView2 view=new();
    readonly Consent consent=new();
    TurnInput? turnInput;
    readonly Speech speech=new();
    readonly Dictionary<string,BrowserWindow> browserSessions=new();
    CancellationTokenSource? active,projectJob;
    bool closed;
    internal bool DarkFrame {get;private set;}
    public void TrayAction(string name){
        if(InitializedView)Post(new{kind="tray",name});
    }
    bool startupRead;
    object? TakeResumeRequest(){
        if(startupRead)return null;
        startupRead=true;
        var args=Environment.GetCommandLineArgs();
        return args is [_, "--resume-model", var id, var size]&&id.Length is >0 and <=256&&
            int.TryParse(size,out int context)&&context is >=512 and <=4194304?new{id,context}:null;
    }
    internal bool InitializedView {get;private set;}
    internal bool SessionEnding {get;set;}
    internal bool ExitApproved {get;private set;}
    internal bool RestartRequested {get;private set;}
    string? quitToken;
    bool changingKeys;
    bool deleting;
    ImportedChat[]? importPreview;
    internal Func<bool> ShouldExit {get;set;}=()=>true;
    public Shell(Store data) {
        store=data;backend.Start(data);
        Loaded+=(_,_)=>store.Jobs.Start();
        Title=AppTitle;Width=Math.Min(SystemParameters.WorkArea.Width,1280);
        Height=Math.Min(SystemParameters.WorkArea.Height,840);MinWidth=680;MinHeight=530;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Content=view;Loaded+=Start;
        Closing+=(_,e)=>{
            if(SessionEnding||ExitApproved||!ShouldExit()||active==null)return;
            e.Cancel=true;
            Dispatcher.InvokeAsync(()=>{
                if(closed)return;
                if(!IsVisible)Show();
                if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
                Activate();
                if(quitToken!=null)return;
                quitToken=Guid.NewGuid().ToString("N");
                Post(new{kind="quitRequest",token=quitToken});
            });
        };
        Closed+=(_,_)=>{closed=true;active?.Cancel();projectJob?.Cancel();store.Jobs.Dispose();view.Dispose();backend.Dispose();};
    }
    async void Start(object sender,RoutedEventArgs args){
        try{
            var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(store.Root,"WebView"));
            await view.EnsureCoreWebView2Async(env);
            var web=view.CoreWebView2;
            web.SetVirtualHostNameToFolderMapping("prism.local",Path.Combine(AppContext.BaseDirectory,"www"),CoreWebView2HostResourceAccessKind.Deny);
            web.Settings.AreHostObjectsAllowed=false;
            web.Settings.AreDevToolsEnabled=false;
            web.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.Settings.IsStatusBarEnabled=false;
            web.Settings.IsPasswordAutosaveEnabled=false;
            web.Settings.IsGeneralAutofillEnabled=false;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri!=Page;
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.WebMessageReceived+=Receive;
            web.Navigate(Page);
            InitializedView=true;
        }catch(Exception e){MessageBox.Show(T("无法初始化 WebView2。","WebView2 could not start. ")+e.Message,"Prism");Close();}
    }
    void Post(object message){
        if(closed)return;
        var json=JsonSerializer.Serialize(message,Store.Json);
        if(!Dispatcher.CheckAccess()){
            Dispatcher.BeginInvoke(()=>{if(!closed)view.CoreWebView2.PostWebMessageAsJson(json);});
            return;
        }
        view.CoreWebView2.PostWebMessageAsJson(json);
    }
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    internal int CaptionResult {get;private set;}=-1;
    void SetFrame(JsonElement p){
        English=p.S("language")=="en";
        if(SystemParameters.HighContrast)return;
        const int immersiveDark=20,captionColor=35,textColor=36;
        var hwnd=new WindowInteropHelper(this).Handle;
        DarkFrame=p.Get("dark").ValueKind==JsonValueKind.True;
        int dark=DarkFrame?1:0;
        int caption=(int)(p.N("caption")&0xffffff),text=(int)(p.N("text")&0xffffff);
        Background=new SolidColorBrush(Color.FromRgb((byte)caption,(byte)(caption>>8),(byte)(caption>>16)));
        _=DwmSetWindowAttribute(hwnd,immersiveDark,ref dark,sizeof(int));
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000))return;
        CaptionResult=DwmSetWindowAttribute(hwnd,captionColor,ref caption,sizeof(int));
        _=DwmSetWindowAttribute(hwnd,textColor,ref text,sizeof(int));
    }
    async void Receive(object? sender,CoreWebView2WebMessageReceivedEventArgs e){
        if(closed||e.Source!=Page)return;
        string id="";
        try{
            var msg=JsonSerializer.Deserialize<JsonElement>(e.WebMessageAsJson);
            id=msg.S("id");
            var result=await Run(id,msg.S("method"),msg.Get("data"));
            Post(new{id,result});
        }catch(Exception error){
            var text=error is OperationCanceledException?T("操作已取消或超时。","Canceled or timed out."):error.Message;
            Post(new{id,error=text});
        }
    }
    async Task<object> RemoveData(Action remove){
        deleting=true;
        try{
            await view.CoreWebView2.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache |
                CoreWebView2BrowsingDataKinds.CacheStorage | CoreWebView2BrowsingDataKinds.IndexedDb |
                CoreWebView2BrowsingDataKinds.WebSql | CoreWebView2BrowsingDataKinds.FileSystems |
                CoreWebView2BrowsingDataKinds.GeneralAutofill);
            remove();
            return store.Config.View();
        }finally{deleting=false;}
    }
    async Task<object?> Run(string op,string method,JsonElement p){
        if(deleting&&method is "delete" or "archive" or "organize" or "save" or "read" or "importSave" or "access" or "defaultAccess" or "branch" or "chat" or "compact" or "load" or "unload" or "removeModel")
            throw new InvalidOperationException(T("正在清理对话，请稍后再试。","Prism is deleting chats. Try again shortly."));
        var strata=new Strata(backend.Client);
        if(method is "status" or "monitor" or "load" or "unload" or "service" or "serviceKey" or "updates" or "update" or "restart" or "engines" or "useEngine" or "removeEngine" or "install" or "installPlan" or "removeModel" or "cancelJob" or "directory"
            ||(method is "chat" or "compact"&&p.S("remoteId")==""))
            await backend.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        var ct=CancellationToken.None;
        if(active!=null&&method is "load" or "unload" or "configure" or "delete" or "archive" or "install" or "removeModel" or "update" or "useEngine" or "removeEngine" or "directory" or "remoteSave" or "remoteDelete")throw new InvalidOperationException(T("请先停止当前回答。","Stop the current response first."));
        switch(method){
            case "frame":SetFrame(p);return null;
            case "init":return new{settings=store.Config.View(),chats=store.List(),resume=TakeResumeRequest()};
            case "remoteSave":store.Change(s=>RemoteModel.Save(s,p));return store.Config.View();
            case "remoteDelete":store.Change(s=>RemoteModel.Delete(s,p.S("id")));return store.Config.View();
            case "remoteTest":await RemoteModel.Test(store.Config,p.S("id"));return null;
            case "managedTrees":return store.TreeView();
            case "openTree":store.OpenTree(p.S("treeId"));return null;
            case "checkGenerated":return ProjectScan.CheckGenerated(p.S("text"));
            case "repairCode":{
                if(active!=null||projectJob!=null)throw new InvalidOperationException(T("请先等待上一次操作完成。","Wait for the previous action to finish."));
                using var job=projectJob=new CancellationTokenSource();
                try{return await ProjectScan.Repair(strata,p.S("model"),p.S("text"),p.S("notes"),job.Token);}
                finally{projectJob=null;}
            }
            case "saveCodeCopy":{
                var picker=new SaveFileDialog{Title=T("另存修复副本","Save repaired copy"),FileName="Prism-review.txt",
                    Filter=T("文本文件","Text files")+"|*.txt",AddToRecent=false,OverwritePrompt=true};
                if(picker.ShowDialog(this)!=true)return false;
                // Use a new text file. The read-only workspace APIs remain unchanged.
                if(Path.GetExtension(picker.FileName).ToLowerInvariant()!=".txt"||Path.Exists(picker.FileName))
                    throw new InvalidDataException(T("请选择新的 .txt 文件名。","Choose a new .txt file name."));
                using var stream=new FileStream(picker.FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                using var writer=new StreamWriter(stream);
                writer.Write(p.S("text"));return true;
            }
            case "cancelProjectJob":projectJob?.Cancel();return null;
            case "projectAction":{
                if(projectJob!=null)throw new InvalidOperationException(T("请先等待上一次操作完成。","Wait for the previous action to finish."));
                string root=store.ProjectFolder(p),action=p.S("action");
                using var job=projectJob=new CancellationTokenSource();
                try{
                    object result;
                    var token=job.Token;
                    bool On(string key)=>p.Get(key).ValueKind==JsonValueKind.True;
                    switch(action){
                        case "reviewFile":result=await Task.Run(()=>ProjectScan.ReviewFile(root,p.S("path"),token),token);break;
                        case "security":{
                            var scope=p.S("scope");
                            if(scope is not ("static" or "light" or "deep"))throw new ArgumentException();
                            var changes=scope=="light"?await ProjectScan.Changed(root,token):null;
                            result=await Task.Run(()=>ProjectScan.Build(root,scope=="deep",token,changes),token);
                            break;
                        }
                        case "add":{
                            var picker=new OpenFolderDialog{Title=T("选择新工作树的父目录","Select a parent directory for the new worktree")};
                            if(picker.ShowDialog(this)!=true)return null;
                            store.ProjectFolder(p);
                            result=await store.AddTree(root,picker.FolderName,On("fetchFirst"),On("cleanupTrees"),checked((int)p.N("treeLimit")),token);
                            break;
                        }
                        case "removeTree":result=await store.RemoveTree(root,p.S("treeId"),token);break;
                        case "restoreTree":result=await store.RestoreTree(root,p.S("treeId"),token);break;
                        case "createBranch":result=await ProjectCommands.CreateBranch(root,p.S("branch"),token);break;
                        case "pushPlan":result=await ProjectCommands.PreviewPush(root,On("forceWithLease"),token);break;
                        case "push":result=await ProjectCommands.Push(root,p.GetProperty("plan").Deserialize<PushPlan>(Store.Json)!,token);break;
                        case "staged":result=await ProjectCommands.Staged(root,token);break;
                        case "commit":result=await ProjectCommands.Commit(root,p.GetProperty("plan").Deserialize<StagedCommit>(Store.Json)!,p.S("message"),token);break;
                        case "commitStats":result=await ProjectCommands.CommitStats(root,token);break;
                        case "draft":
                            if(active!=null)throw new InvalidOperationException(T("请先停止当前回答。","Stop the current response first."));
                            result=await ProjectCommands.Draft(root,p,strata,store.Config,token);
                            break;
                        default:result=await ProjectCommands.Git(root,action,token);break;
                    }
                    store.ProjectFolder(p);
                    return result;
                }finally{projectJob=null;}
            }
            case "voices":return speech.Voices();
            case "voicePlay":speech.Play(p);return null;
            case "voicePlaying":return speech.Playing;
            case "voiceStop":speech.Stop();return null;
            case "runningJobs":return store.Jobs.RunningJobs(p.S("chatId"),p.S("projectId"));
            case "stopService":return store.Jobs.RunningJobs(p.S("chatId"),p.S("projectId"),p.S("runId"));
            case "jobs":return store.Jobs.View();
            case "jobAction":return store.Jobs.Manage(p.S("id"),p.S("action"));
            case "copyWebhook":Clipboard.SetText(store.Jobs.Hook(p.S("id")));return true;
            case "services":case "serviceAdd":case "serviceDelete":return store.Services(method,p);
            case "personal":return store.Personal();
            case "personalSave":return store.UpdatePersonal(p);
            case "importPreview":{
                importPreview=null;
                var picker=new OpenFileDialog{Title=T("选择对话或文本文件","Choose a chat or text file"),Filter="JSON, Markdown, TXT|*.json;*.md;*.txt"};
                if(picker.ShowDialog(this)!=true)return null;
                importPreview=await Task.Run(()=>ChatImport.Parse(picker.FileName));
                return new{file=picker.SafeFileName,chats=importPreview.Length,messages=importPreview.Sum(c=>c.Messages.Length)};
            }
            case "importCancel":importPreview=null;return null;
            case "importSave":{
                var batch=importPreview??throw new InvalidOperationException(T("请重新选择导入文件。","Select the file again."));
                importPreview=null;
                ChatImport.Save(store,batch);
                return store.List();
            }
            case "read":return store.Read(p.S("id"));
            case "branch":return new{chat=store.Branch(p.S("id"),p.GetProperty("index").GetInt32()),settings=store.Config.View()};
            case "save":store.Save(p);return null;
            case "organize":
                if(active!=null&&p.S("action")=="archive")throw new InvalidOperationException(T("请在回答结束后归档。","Wait for the reply to finish before archiving."));
                store.Organize(p.S("kind"),p.S("id"),p.S("action"),p.S("name"),
                    p.Get("details") is {ValueKind:JsonValueKind.Object} details?details.Deserialize<WorkspaceDetails>(Store.Json):null);
                return store.Config.View();
            case "workspaceFolders":{
                var picker=new OpenFolderDialog{Title=T("选择源文件夹","Choose source folders"),Multiselect=true};
                return picker.ShowDialog(this)==true?picker.FolderNames:Array.Empty<string>();
            }
            case "archive":{
                var ids=p.GetProperty("ids").EnumerateArray().Select(x=>Store.CheckId(x.GetString()??"")).ToArray();
                void Apply()=>store.UpdateArchive(p.S("projectId"),ids,p.Get("whole").ValueKind==JsonValueKind.True,p.S("action"));
                if(p.S("action")=="delete")return await RemoveData(Apply);
                Apply();
                return store.Config.View();
            }
            case "delete":{
                var id=Store.CheckId(p.S("id"));
                return await RemoveData(()=>store.Delete(id));
            }
            case "monitor":return await strata.Monitor(ct);
            case "status":{
                var snapshot=await strata.Native(ct,p.Get("force").ValueKind==JsonValueKind.True);
                var status=Strata.Status(snapshot);
                var title=WindowTitle(snapshot.S("engine"));
                if(!closed&&Title!=title)Title=title;
                return status;
            }
            case "service":{
                var result=await strata.Manage(method,p,ct);
                store.Change(s=>{s.Port=(int)p.N("port");s.Lan=p.Get("lan").ValueKind==JsonValueKind.True;});
                return store.Config.View();
            }
            case "serviceKey":
                if(changingKeys)throw new InvalidOperationException(T("请等待上一次密钥操作完成。","Wait for the previous key change to finish."));
                changingKeys=true;
                try{await ServiceKeys.Update(store,p,strata.SetServiceKeys);return store.Config.View();}
                finally{changingKeys=false;}
            case "copyKey":Clipboard.SetText(ServiceKeys.Value(store.Config,p.S("id")));return null;
            case "updates":case "update":case "install":case "installPlan":case "removeModel":case "cancelJob":return await strata.Manage(method,p,ct);
            case "directory":{
                var picker=ModelFolderPicker((await strata.Native(ct)).S("folder"));
                if(picker.ShowDialog(this)==true)await strata.Directory(picker.FolderName);
                return null;
            }
            case "engines":case "useEngine":case "removeEngine":return await strata.Manage(method,p,ct);
            case "load":case "unload":
                return await strata.Operate(method,p.S("id"),p.Get("expected").Rows().Select(v=>v.GetString()??"").ToArray(),p.N("context"),ct,p.Get("tuning"));
            case "configure":
                var changedKeys=new List<string>();
                store.Change(s=>{
                    foreach(var k in p.Get("keys").EnumerateObject()){
                        if(k.Name is not ("exa" or "tavily"))throw new ArgumentException();
                        var key=k.Value.GetString()?.Trim()??"";
                        try{if(s.Secret(k.Name)==key)continue;}
                        catch(InvalidOperationException){ /* Allow replacing an unreadable saved key. */ }
                        s.SetSecret(k.Name,key);
                        changedKeys.Add(k.Name);
                    }
                });
                foreach(var id in changedKeys)store.Search.KeyChanged(id);
                return store.Config.View();
            case "defaultAccess":store.SetDefaultAccess(p.S("mode"));return store.Config.View();
            case "access":store.Change(s=>s.SetAccess(Store.CheckId(p.S("id")),p.S("mode")));return store.Config.View();
            case "forget":store.Change(s=>s.SiteRules.Remove(p.S("host")));return store.Config.View();
            case "approve":
                if(active==null||!consent.Reply(p.S("token"),p.S("answer")))throw new InvalidOperationException(T("请求已过期。","This request has expired."));
                return null;
            case "restart":{
                var snapshot=await strata.Native(ct);
                if(snapshot.Get("controlRestart").ValueKind!=JsonValueKind.True)
                    throw new InvalidOperationException(T("控制组件无需重启。","Control is already up to date."));
                if(active!=null||projectJob!=null||deleting||changingKeys||snapshot.Get("jobs").Rows().Any(j=>j.S("state")=="running"))
                    throw new InvalidOperationException(T("请等待当前操作完成。","Wait for the current operation to finish."));
                if(!closed&&!ExitApproved){
                    RestartRequested=true;
                    ExitApproved=true;
                    _=Dispatcher.InvokeAsync(Close);
                }
                return null;
            }
            case "quitDecision":{
                if(quitToken==null||p.S("token")!=quitToken)throw new InvalidOperationException(T("退出请求已过期。","The quit request expired."));
                quitToken=null;
                if(p.Get("accepted").ValueKind==JsonValueKind.True){
                    ExitApproved=true;
                    _=Dispatcher.InvokeAsync(Close);
                }
                return null;
            }
            case "stop":active?.Cancel();return null;
            case "steer":return active?.IsCancellationRequested==false&&turnInput?.Add(p)==true;
            case "chat":case "compact":{
                if(active!=null)throw new InvalidOperationException(T("正在生成回答。","A reply is in progress."));
                using var live=active=new CancellationTokenSource();
                async Task<ToolOutput> Browse(Uri url,JsonElement args,CancellationToken token){
                    var chatId=Store.CheckId(p.S("chatId"));
                    if(!browserSessions.TryGetValue(chatId,out var browser)){
                        if(args.S("action") is not ("open" or "new_tab"))throw new InvalidDataException(T("请先打开网页。","Open the page first."));
                        browser=new BrowserWindow(this,store,url);
                        browser.Closed+=(_,_)=>browserSessions.Remove(chatId);
                        browserSessions.Add(chatId,browser);
                        browser.Show();
                        return await browser.Automate(url,args,token,opening:true);
                    }
                    return await browser.Automate(url,args,token);
                }
                void Send(string name,object value)=>Post(new{id=op,kind=name,value});
                turnInput=method=="chat"?new TurnInput(p.S("chatId"),p.S("turnId")):null;
                var agent=new Agent(strata,store,consent,Send){Browse=Browse,Input=turnInput};
                try{return await agent.Chat(p,live.Token,method=="compact");}
                catch{live.Cancel();throw;}
                finally{turnInput?.Close();turnInput=null;active=null;}
            }
            case "attach":{
                var dialog=new OpenFileDialog{Multiselect=true,Title=T("添加文件或图片","Add a file or image")};
                var folders=store.Config.Projects.GetValueOrDefault(p.S("projectId"))?.Details?.Folders;
                if(folders is {Length:>0}){
                    dialog.InitialDirectory=folders.FirstOrDefault(Directory.Exists)??"";
                    foreach(var folder in folders)dialog.CustomPlaces.Add(new FileDialogCustomPlace(folder));
                }
                if(dialog.ShowDialog(this)!=true)return Array.Empty<Attachment>();
                if(dialog.FileNames.Length>8)throw new InvalidDataException(T("每次最多选择 8 个文件。","Select up to 8 files."));
                return await Task.Run(()=>dialog.FileNames.Select(Attachment.Read).ToArray());
            }
            case "paste":{
                var bitmap=Clipboard.GetImage();
                if(bitmap==null)throw new InvalidOperationException(T("找不到剪贴板图片。","No image on the clipboard."));
                bitmap.Freeze();
                return await Task.Run(()=>Attachment.FromImage(T("剪贴板图片.jpg","Clipboard image.jpg"),bitmap));
            }
            case "copy":Clipboard.SetText(p.S("text"));return null;
            case "dictate":DesktopActions.Dictate(new WindowInteropHelper(this).Handle);return null;
            case "windows":return DesktopActions.List();
            case "windowAction":DesktopActions.Apply(p.S("id"),p.S("action"));return null;
            case "computerUse":
                store.Change(s=>s.ComputerUse=p.Get("enabled").ValueKind==JsonValueKind.True);
                return store.Config.View();
            case "connections":return store.Connections();
            case "saveConnection":return store.ChangeConnection(p,false);
            case "removeConnection":return store.ChangeConnection(p,true);
            case "connect":{
                var item=store.Connections().SingleOrDefault(c=>c.Id==p.S("id")&&c.Kind==p.S("kind"));
                if(item==null)throw new InvalidOperationException(T("找不到该连接。","Connection not found."));
                item.Open();return null;
            }
            case "browserSetting":
                store.BrowserPreference(p.S("key"),p.GetProperty("enabled").GetBoolean());return store.Config.View();
            case "downloadFolder":store.PickDownloads(this,p.Get("reset").ValueKind==JsonValueKind.True);return store.Config.View();
            case "browserRecords":return store.BrowserRecords(p.GetProperty("downloads").GetBoolean());
            case "forgetRecord":return store.RemoveBrowser(p.GetProperty("downloads").GetBoolean(),p.S("id"));
            case "showDownload":store.ShowDownload(p.S("id"));return null;
            case "clearBrowser":
                foreach(var window in OwnedWindows.OfType<BrowserWindow>().ToArray())await window.ClearSiteData();
                store.RemoveBrowser(false,"*");return null;
            case "browse":
            case "externalLink":
            case "link":
                var address=BrowserWindow.UserAddress(p.S("url"));
                if(method=="browse"||method=="link"&&store.Config.BuiltInBrowser)new BrowserWindow(this,store,address,manual:true).Show();
                else Process.Start(new ProcessStartInfo(address.AbsoluteUri){UseShellExecute=true});
                return null;
            default:throw new ArgumentException(T("未知操作。","Unknown operation."));
        }
    }
}
