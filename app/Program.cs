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
        using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Prism.Workspace.Show");
        using var mutex=new Mutex(true,@"Local\Prism.Workspace",out bool first);
        if(!first){show.Set();return;}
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
        }catch(Exception e){MessageBox.Show(e.Message,T("Prism 启动失败","Prism failed to start"),MessageBoxButton.OK,MessageBoxImage.Error);}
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
    CancellationTokenSource? active;
    bool closed;
    internal bool DarkFrame {get;private set;}
    public void TrayAction(string name){
        if(InitializedView)Post(new{kind="tray",name});
    }
    internal bool InitializedView {get;private set;}
    internal bool SessionEnding {get;set;}
    internal bool ExitApproved {get;private set;}
    string? quitToken;
    bool changingKeys;
    bool deleting;
    internal Func<bool> ShouldExit {get;set;}=()=>true;
    public Shell(Store data) {
        store=data;backend.Start(data);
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
        Closed+=(_,_)=>{closed=true;active?.Cancel();view.Dispose();backend.Dispose();};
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
        if(!closed)view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message,Store.Json));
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
    async Task<object> RemoveData(Strata strata,string[] ids,Action remove){
        deleting=true;
        try{
            // A running local engine shares its prompt slots across requests. Only release an instance that saw the chat.
            await store.ReleaseCaches(ids,async id=>{
                var state=await strata.Native(CancellationToken.None);
                if(state.Get("instances").Rows().Any(i=>i.S("id")==id))
                    await strata.Operate("unload",id,[],0,CancellationToken.None);
            });
            await view.CoreWebView2.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache |
                CoreWebView2BrowsingDataKinds.CacheStorage | CoreWebView2BrowsingDataKinds.IndexedDb |
                CoreWebView2BrowsingDataKinds.WebSql | CoreWebView2BrowsingDataKinds.FileSystems |
                CoreWebView2BrowsingDataKinds.GeneralAutofill);
            remove();
            return store.Config.View();
        }finally{deleting=false;}
    }
    async Task<object?> Run(string op,string method,JsonElement p){
        if(deleting&&method is "delete" or "archive" or "organize" or "save" or "read" or "access" or "rule" or "branch" or "chat" or "compact" or "load" or "unload" or "removeModel")
            throw new InvalidOperationException(T("正在清理对话，请稍后再试。","Prism is deleting chats. Try again shortly."));
        var strata=new Strata(backend.Client);
        if(method is "status" or "monitor" or "load" or "unload" or "service" or "serviceKey" or "updates" or "update" or "engines" or "useEngine" or "removeEngine" or "install" or "installPlan" or "removeModel" or "cancelJob" or "directory"
            ||(method is "chat" or "compact"&&p.S("remoteId")==""))
            await backend.Ready.WaitAsync(TimeSpan.FromSeconds(20));
        var ct=CancellationToken.None;
        if(active!=null&&method is "load" or "unload" or "configure" or "delete" or "archive" or "access" or "install" or "removeModel" or "update" or "useEngine" or "removeEngine" or "directory" or "remoteSave" or "remoteDelete")throw new InvalidOperationException(T("请先停止当前回答。","Stop the current response first."));
        switch(method){
            case "frame":SetFrame(p);return null;
            case "init":return new{settings=store.Config.View(),chats=store.List()};
            case "remoteSave":store.Change(s=>RemoteModel.Save(s,p));return store.Config.View();
            case "remoteDelete":store.Change(s=>RemoteModel.Delete(s,p.S("id")));return store.Config.View();
            case "remoteTest":await RemoteModel.Test(store.Config,p.S("id"));return null;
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
                if(p.S("action")=="delete")return await RemoveData(strata,ids,Apply);
                Apply();
                return store.Config.View();
            }
            case "delete":{
                var id=Store.CheckId(p.S("id"));
                return await RemoveData(strata,[id],()=>store.Delete(id));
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
            case "access":store.Change(s=>s.SetAccess(p.S("id"),p.S("mode")));return store.Config.View();
            case "rule":store.Change(s=>s.SetRule(p.S("id"),p.S("tool"),p.S("mode")));return store.Config.View();
            case "forget":store.Change(s=>s.SiteRules.Remove(p.S("host")));return store.Config.View();
            case "approve":
                if(active==null||!consent.Reply(p.S("token"),p.S("answer")))throw new InvalidOperationException(T("请求已过期。","This request has expired."));
                return null;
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
            case "chat":case "compact":{
                if(active!=null)throw new InvalidOperationException(T("正在生成回答。","A reply is in progress."));
                using var live=active=new CancellationTokenSource();
                var agent=new Agent(strata,store,consent,(name,value)=>Post(new{id=op,kind=name,value}));
                try{return await agent.Chat(p,live.Token,method=="compact");}
                finally{active=null;}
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
            case "link":
                var address=WebTools.Address(p.S("url"));
                Process.Start(new ProcessStartInfo(address.AbsoluteUri){UseShellExecute=true});return null;
            default:throw new ArgumentException(T("未知操作。","Unknown operation."));
        }
    }
}
