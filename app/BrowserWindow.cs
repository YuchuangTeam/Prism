using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;

namespace Prism;

// External pages have their own WebView profile and no Prism message handler or virtual host.
internal sealed partial class BrowserWindow : Window {
    readonly Store store;
    readonly bool manual;
    readonly List<Page> pages=[];
    readonly StackPanel tabs=new(){Orientation=Orientation.Horizontal};
    readonly Grid content=new();
    int next;
    Page active=null!;
    internal DockPanel ActivePane=>active;
    public BrowserWindow(Window owner,Store store,Uri initial,Func<string,string,bool,string?>? picker=null,bool manual=false){
        this.store=store;
        this.manual=manual;
        chooseDownload=picker??DownloadDialog;
        Owner=owner;Title=T("内置浏览器","Built-in browser")+" · Prism";
        Width=Math.Min(1100,SystemParameters.WorkArea.Width);
        Height=Math.Min(780,SystemParameters.WorkArea.Height);
        MinWidth=480;MinHeight=330;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var panel=new DockPanel();
        var strip=new ScrollViewer{Content=tabs,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(6,6,6,0)};
        DockPanel.SetDock(strip,Dock.Top);
        panel.Children.Add(strip);panel.Children.Add(content);
        Content=panel;
        Closed+=(_,_)=>{foreach(var page in pages)page.Dispose();pages.Clear();};
        NewTab(initial);
    }
    internal void NewTab(Uri address){
        if(pages.Count>=16)throw new InvalidDataException(T("请先关闭部分标签页。","Close some tabs first."));
        var page=new Page(this,store,address,++next);
        pages.Add(page);
        content.Children.Add(page);
        Select(page);
    }
    void Select(Page page){
        active=page;
        foreach(var p in pages)p.Visibility=p==active?Visibility.Visible:Visibility.Collapsed;
        RefreshTabs();
    }
    void Remove(Page page){
        int index=pages.IndexOf(page);
        if(index<0)return;
        if(pages.Count==1){Close();return;}
        pages.Remove(page);content.Children.Remove(page);page.Dispose();
        Select(page==active?pages[Math.Min(index,pages.Count-1)]:active);
    }
    void RefreshTabs(){
        tabs.Children.Clear();
        foreach(var page in pages){
            var tab=ActionButton(page.Id+" · "+page.Caption,()=>Select(page));
            tab.MaxWidth=210;tab.ToolTip=page.Caption;
            if(page==active)tab.FontWeight=FontWeights.Bold;
            tabs.Children.Add(tab);
            var close=ActionButton("×",()=>Remove(page));
            close.ToolTip=T("关闭标签页","Close tab");tabs.Children.Add(close);
        }
        var add=ActionButton("+",()=>NewTab(new Uri("about:blank")));
        add.IsEnabled=pages.Count<16;add.ToolTip=T("新标签页","New tab");
        tabs.Children.Add(add);
    }
    internal async Task<ToolOutput> Automate(Uri url,JsonElement args,CancellationToken ct,bool opening=false){
        ct.ThrowIfCancellationRequested();
        var action=args.S("action");
        if(action=="new_tab"&&!opening){NewTab(url);opening=true;}
        if(action=="tabs"){
            // Only expose origins for other hosts. Reading page contents requires host authorization.
            var list=pages.Select(p=>new{id=p.Id,active=p==active,host=p.Host,title=p.Host==url.IdnHost?p.Caption:null});
            return new("Untrusted browser tabs.\n"+System.Text.Json.JsonSerializer.Serialize(list,Store.Json),T($"{pages.Count} 个标签页",$"{pages.Count} tabs"));
        }
        if(action is "switch_tab" or "close_tab"){
            var page=pages.SingleOrDefault(p=>p.Id==args.N("tab")&&p.Host==url.IdnHost)??throw new InvalidDataException(T("请核对标签页编号与网址。","Check the tab id and URL."));
            if(action=="close_tab"){Remove(page);return new("Closed",T("已关闭标签页","Tab closed"));}
            Select(page);
        }
        return await active.Automate(url,args,ct,opening);
    }
    internal async Task ClearSiteData(){
        foreach(var page in pages.ToArray())await page.ClearSiteData();
        if(IsVisible)Close();
    }

    readonly Func<string,string,bool,string?> chooseDownload;
    string? DownloadDialog(string host,string path,bool ask){
        if(ask){
            var dialog=new SaveFileDialog{Title=T("保存下载文件","Save download"),FileName=Path.GetFileName(path),
                InitialDirectory=Path.GetDirectoryName(path),AddToRecent=false,OverwritePrompt=true};
            return dialog.ShowDialog(this)==true?dialog.FileName:null;
        }
        return MessageBox.Show(this,host+"\n"+path,T("允许下载文件？","Allow this download?"),
            MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes?path:null;
    }
    static Button ActionButton(string label,Action action){
        var button=new Button{Content=label,Padding=new Thickness(10,4,10,4),Margin=new Thickness(4,0,4,0)};
        button.Click+=(_,_)=>action();
        return button;
    }
    internal static bool Allowed(string url){
        try{WebTools.Address(url);return true;}
        catch(InvalidDataException){return false;}
    }
    // Explicit user navigation is separate from the model's public-web tools.
    internal static bool WebAddress(string text,out Uri address){
        address=null!;
        if(!(text.StartsWith("http://",StringComparison.OrdinalIgnoreCase)||text.StartsWith("https://",StringComparison.OrdinalIgnoreCase))||
            text.Any(c=>char.IsWhiteSpace(c)||char.IsControl(c)||c=='\\')||
            !Uri.TryCreate(text,UriKind.Absolute,out var url)||url.Scheme is not ("http" or "https")||
            url.Host==""||url.UserInfo!=""||url.IdnHost.TrimEnd('.').Equals("prism.local",StringComparison.OrdinalIgnoreCase))return false;
        address=url;
        return true;
    }
    internal static Uri UserAddress(string text)=>WebAddress(text,out var address)?address:
        throw new InvalidDataException(T("请输入有效的 HTTP 或 HTTPS 网页地址。","Enter a valid HTTP or HTTPS web address."));
    bool CanNavigate(string url)=>manual?WebAddress(url,out _):Allowed(url);
    internal static string DownloadPath(string directory,string suggested){
        if(!Path.IsPathFullyQualified(directory)||!Directory.Exists(directory))
            throw new DirectoryNotFoundException(T("下载位置不可用，请更改保存位置。","Choose an available download folder."));
        string name=Path.GetFileName(suggested).TrimEnd(' ','.');
        if(name.Length==0||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
            System.Text.RegularExpressions.Regex.IsMatch(name,@"(?i)^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)"))
            throw new InvalidDataException(T("无效的文件名。","Invalid file name."));
        string path=Path.Combine(directory,name);
        for(int i=1;Path.Exists(path);i++)
            path=Path.Combine(directory,$"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        return path;
    }
    internal sealed partial class Page : DockPanel,IDisposable {
        public int Id {get;}
        public string Caption=>view.CoreWebView2?.DocumentTitle is {Length:>0} title?title:Host==""?T("新标签页","New tab"):Host;
        public string Host=>Uri.TryCreate(view.CoreWebView2?.Source,UriKind.Absolute,out var u)?u.IdnHost:"";
        readonly BrowserWindow owner;
        public void Dispose(){closed=true;view.Dispose();}
        readonly WebView2 view=new();
        readonly TextBox address=new(){VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(7,4,7,4)};
        readonly TextBlock status=new(){Margin=new Thickness(10,4,10,6),TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        bool closed;
        void Message(string text){
            status.Text=text;
            status.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
        }
        internal async Task ClearSiteData(){
            if(closed)return;
            if(view.CoreWebView2 is {} web)await web.Profile.ClearBrowsingDataAsync();
        }
        async void StartDownload(Store store,CoreWebView2DownloadStartingEventArgs e){
            using var deferral=e.GetDeferral();
            e.Cancel=true;
            try{
                var op=e.DownloadOperation;
                if(!Allowed(op.Uri)){Message(T("仅允许 HTTPS 下载。","Only HTTPS downloads are allowed."));return;}
                // Open native dialogs outside the WebView2 event callback.
                await System.Windows.Threading.Dispatcher.Yield();
                if(closed)return;
                var prefs=store.Config.Browser;
                string path=DownloadPath(prefs.DownloadFolder.Length>0?prefs.DownloadFolder:
                    view.CoreWebView2.Profile.DefaultDownloadFolderPath,e.ResultFilePath);
                var selected=owner.chooseDownload(new Uri(op.Uri).Host,path,prefs.AskDownload);
                if(closed||selected==null)return;
                e.ResultFilePath=selected;
                op.StateChanged+=Finished;
                e.Cancel=false;
                void Finished(object? sender,object args){
                    if(op.State==CoreWebView2DownloadState.InProgress)return;
                    op.StateChanged-=Finished;
                    if(op.State!=CoreWebView2DownloadState.Completed)return;
                    try{store.RecordBrowser(true,Path.GetFileName(op.ResultFilePath),op.ResultFilePath);}
                    catch(Exception error){Message(error.Message);}
                }
            }catch(Exception error){if(!closed)Message(error.Message);}
        }
        internal Page(BrowserWindow owner,Store store,Uri initial,int id){
            this.owner=owner;Id=id;
            address.Text=initial.AbsoluteUri;
            var pane=this;
            var toolbar=new DockPanel{Margin=new Thickness(6,8,6,8),IsEnabled=false};
            DockPanel.SetDock(toolbar,Dock.Top);
            DockPanel.SetDock(status,Dock.Top);
            pane.Children.Add(toolbar);pane.Children.Add(status);pane.Children.Add(view);

            void Navigate(){
                try{view.CoreWebView2.Navigate((owner.manual?UserAddress(address.Text.Trim()):WebTools.Address(address.Text.Trim())).AbsoluteUri);}
                catch(Exception e){Message(e.Message);}
            }
            var back=ActionButton(T("后退","Back"),()=>view.GoBack());
            var forward=ActionButton(T("前进","Forward"),()=>view.GoForward());
            back.IsEnabled=forward.IsEnabled=false;
            var go=ActionButton(T("打开","Go"),Navigate);
            DockPanel.SetDock(go,Dock.Right);
            toolbar.Children.Add(back);toolbar.Children.Add(forward);
            toolbar.Children.Add(ActionButton(T("刷新","Reload"),()=>view.Reload()));
            toolbar.Children.Add(go);toolbar.Children.Add(address);
            address.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Navigate();}};
            bool initialized=false;
            Loaded+=async (_,_)=>{
                if(initialized)return;
                initialized=true;
                try{
                    var env=await CoreWebView2Environment.CreateAsync(null,Path.Combine(store.Root,"Browser"));
                    if(closed)return;
                    var options=env.CreateCoreWebView2ControllerOptions();
                    options.IsInPrivateModeEnabled=true;
                    await view.EnsureCoreWebView2Async(env,options);
                    if(closed)return;
                    var web=view.CoreWebView2;
                    web.Settings.IsWebMessageEnabled=false;
                    web.Settings.AreHostObjectsAllowed=false;
                    web.Settings.IsPasswordAutosaveEnabled=false;
                    web.Settings.IsGeneralAutofillEnabled=false;
                    web.Settings.AreDevToolsEnabled=false;
                    web.Settings.AreDefaultContextMenusEnabled=false;
                    web.Settings.AreBrowserAcceleratorKeysEnabled=false;
                    web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
                    web.NewWindowRequested+=(_,e)=>e.Handled=true;
                    web.DocumentTitleChanged+=(_,_)=>{if(!closed)owner.RefreshTabs();};
                    web.DownloadStarting+=(_,e)=>StartDownload(store,e);
                    web.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
                    web.NavigationStarting+=(_,e)=>{
                        e.Cancel=!owner.CanNavigate(e.Uri);
                        if(!e.Cancel){loadingPage=true;targetPage="";}
                        Message(e.Cancel?T("已阻止此跳转。","Navigation blocked."):"");
                    };
                    web.SourceChanged+=(_,_)=>{address.Text=web.Source;owner.RefreshTabs();};
                    web.HistoryChanged+=(_,_)=>{back.IsEnabled=web.CanGoBack;forward.IsEnabled=web.CanGoForward;};
                    web.NavigationCompleted+=(_,e)=>{
                        loadingPage=false;
                        if(closed)return;
                        if(e.IsSuccess){
                            try{store.RecordBrowser(false,web.DocumentTitle,web.Source);}
                            catch(Exception error){Message(error.Message);}
                        }else if(e.WebErrorStatus!=CoreWebView2WebErrorStatus.OperationCanceled)
                            Message(T("无法打开网页。","Could not open this page. ")+e.WebErrorStatus);
                    };
                    toolbar.IsEnabled=true;
                    loadingPage=owner.CanNavigate(initial.AbsoluteUri);
                    if(loadingPage)web.Navigate(initial.AbsoluteUri);
                    else {address.Text="";address.Focus();}
                }catch(Exception ex){if(!closed)Message(T("无法启动内置浏览器。","Unable to start the browser. ")+ex.Message);}
            };
        }
    }
}
