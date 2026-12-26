using Prism;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class DesktopTests {
    static void Check(bool pass,string name){
        if(!pass)throw new Exception(name);
        Console.WriteLine("OK "+name);
    }
    // Exercise the installed WebView2 without contacting an external server or showing a test window.
    public static async Task Browser(string root){
        var owner=new Window{ShowInTaskbar=false,ShowActivated=false,Opacity=0};
        owner.Show();
        var browserStore=new Store(Path.Combine(root,"Isolated browser"));
        browserStore.Change(s=>s.Browser=new BrowserOptions(true,browserStore.Root,true));
        bool prompted=false;
        var window=new BrowserWindow(owner,browserStore,new Uri("about:blank"),(host,path,ask)=>{prompted=ask&&host=="browser.example.invalid";return path;}){ShowInTaskbar=false,ShowActivated=false,Opacity=0};
        try{
            window.Show();
            var pane=window.ActivePane;
            var view=pane.Children.OfType<WebView2>().Single();
            for(int i=0;i<150&&!pane.Children[0].IsEnabled;i++)await Task.Delay(100);
            if(!pane.Children[0].IsEnabled)throw new Exception("WebView2 startup: "+pane.Children.OfType<TextBlock>().Single().Text);
            var web=view.CoreWebView2;
            Check(web.Profile.IsInPrivateModeEnabled&&!web.Settings.IsWebMessageEnabled&&!web.Settings.AreHostObjectsAllowed,
                "browser has an isolated private profile without native messaging");
            web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            web.WebResourceRequested+=(_,e)=>{
                bool file=e.Request.Uri.EndsWith("fixture.txt");
                e.Response=web.Environment.CreateWebResourceResponse(
                    new MemoryStream(Encoding.UTF8.GetBytes(file?"download fixture":"""<title>Local test</title><input><button onclick="document.querySelector('output').textContent=document.querySelector('input').value">Go</button><output></output>""")),200,"OK",
                    file?"Content-Type: application/octet-stream\r\nContent-Disposition: attachment; filename=fixture.txt":"Content-Type: text/html");
            };
            web.Navigate("https://browser.example.invalid/");
            for(int i=0;i<100&&web.DocumentTitle!="Local test";i++)await Task.Delay(100);
            Check(web.DocumentTitle=="Local test","browser renders intercepted HTTPS test document");
            for(int i=0;i<60&&browserStore.BrowserRecords(false).Length==0;i++)await Task.Delay(50);
            Check(browserStore.BrowserRecords(false).Single().Location=="https://browser.example.invalid/","only successful HTTPS navigation enters history");
            var pageUrl=new Uri("https://browser.example.invalid/");
            async Task<JsonElement> Act(string action,string target="",string text=""){
                var result=await window.Automate(pageUrl,JsonSerializer.SerializeToElement(new{action,target,text}),CancellationToken.None);
                return JsonSerializer.Deserialize<JsonElement>(result.Output.Split('\n',2)[1]);
            }
            var targets=(await Act("read")).Get("targets");
            string stale=targets[1].S("id");
            var filled=await Act("fill",targets[0].S("id"),"example 'data'");
            bool rejected=false;
            try{await Act("click",stale);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"browser refuses stale ids");
            var fresh=await Act("read");
            var clicked=await Act("click",fresh.Get("targets")[1].S("id"));
            Check(clicked.S("text").Contains("example 'data'"),"browser reads, fills and clicks a local rendered document");
            web.Navigate("https://browser.example.invalid/fixture.txt");
            for(int i=0;i<100&&browserStore.BrowserRecords(true).Length==0;i++)await Task.Delay(100);
            var saved=browserStore.BrowserRecords(true).SingleOrDefault();
            Check(prompted&&saved?.Location==Path.Combine(browserStore.Root,"fixture.txt")&&File.ReadAllText(saved.Location)=="download fixture",
                "WebView2 download honors location, asks before saving, and records the completed file");
            var denied=new TaskCompletionSource<bool>();
            web.NavigationStarting+=(_,e)=>{if(e.Uri.StartsWith("http://"))denied.TrySetResult(e.Cancel);};
            web.Navigate("http://browser.example.invalid/");
            Check(await denied.Task.WaitAsync(TimeSpan.FromSeconds(4)),"browser rejects non-HTTPS navigation in WebView2");
            window.NewTab(new Uri("about:blank"));
            Check(window.ActivePane!=pane&&(await Act("tabs")).GetArrayLength()==2,"independent browser tabs");
            await window.Automate(pageUrl,JsonSerializer.SerializeToElement(new{action="switch_tab",tab=1}),CancellationToken.None);
            Check(window.ActivePane==pane,"switching tabs preserves the WebView");
            await window.Automate(pageUrl,JsonSerializer.SerializeToElement(new{action="close_tab",tab=1}),CancellationToken.None);
            Check((await Act("tabs")).GetArrayLength()==1,"closing one tab keeps other tabs alive");
            await window.ClearSiteData();
            Check(!window.IsVisible,"clear site data closes the isolated browser window");
            var manual=new BrowserWindow(owner,browserStore,new Uri("about:blank"),manual:true){ShowInTaskbar=false,ShowActivated=false,Opacity=0};
            manual.Show();
            pane=manual.ActivePane;
            for(int i=0;i<150&&!pane.Children[0].IsEnabled;i++)await Task.Delay(100);
            var browser=pane.Children.OfType<WebView2>().Single().CoreWebView2;
            browser.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            browser.WebResourceRequested+=(_,e)=>e.Response=browser.Environment.CreateWebResourceResponse(
                new MemoryStream(Encoding.UTF8.GetBytes("<title>Preview</title>")),200,"OK","Content-Type: text/html");
            foreach(string url in new[]{"http://127.0.0.1:3000/admin","http://example.invalid:8080/view?tab=2#top","https://example.invalid/docs"}){
                var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                browser.NavigationCompleted+=(_,e)=>loaded.TrySetResult(e.IsSuccess);
                browser.Navigate(BrowserWindow.UserAddress(url).AbsoluteUri);
                Check(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5))&&browser.Source==url&&browserStore.BrowserRecords(false).First().Location==url,
                    "manual navigation and history "+url);
            }
            manual.Close();
        }finally{owner.Close();}
    }
    public static void Verify(string root){
        var store=new Store(Path.Combine(root,"Desktop"));
        var saved=store.ChangeConnection(JsonSerializer.SerializeToElement(new{kind="ssh",name="Test",host="dev.example.org",port=22,user="demo"}),false).Single();
        var info=new Store(store.Root).Connections().Single().Client();
        Check(info.FileName.EndsWith(@"OpenSSH\ssh.exe")&&info.ArgumentList.SequenceEqual(new[]{"-p","22","-l","demo","dev.example.org"})&&
              !Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(store.Root,"connections.bin"))).Contains(saved.Host),"encrypted SSH profile and separate SSH arguments");
        var changed=store.ChangeConnection(JsonSerializer.SerializeToElement(new{id=saved.Id,kind="ssh",name="Updated",host="dev.example.org",port=2222,user=""}),false);
        Check(changed.Single().Port==2222&&changed.Single().Id==saved.Id,"edit connection in place");
        try{store.ChangeConnection(JsonSerializer.SerializeToElement(new{kind="devices",name="Desktop",host="::1",port=3389}),false);
            throw new Exception("retired connection type accepted");}
        catch(InvalidDataException){Check(store.Connections().Count==1,"only SSH profiles can be launched or changed");}
        foreach(var bad in new[]{saved with {Host="-bad"},saved with {Host="test host"},saved with {User="user\nname"},saved with {Port=0},saved with {Kind="other"}}){
            try{bad.Client();throw new Exception("Invalid connection accepted");}catch(InvalidDataException){}
        }
        Check(store.ChangeConnection(JsonSerializer.SerializeToElement(new{id=saved.Id,kind="ssh"}),true).Count==0,"remove an SSH connection");
        Check(BrowserWindow.Allowed("https://www.example.org/")&&
              !new[]{"file:///C:/test","https://prism.local/index.html","https://localhost/","http://example.org/","https://a:b@example.org/","javascript:alert()"}.Any(BrowserWindow.Allowed),
              "built-in browser restricts top-level navigation");
        Check(new[]{"http://127.0.0.1:3000/","https://localhost:8443/p","http://[::1]:3000/setup","http://intranet/",
                "https://例子.测试/中文","https://www.example.org:444/path?foo=1&bar=two#tab"}.All(u=>BrowserWindow.WebAddress(u,out _))&&
              !new[]{"file:///C:/test","https://prism.local/","https://name:pass@example.org/","http://host:70000/",
                "javascript:void(0)","https:///broken","data:text/plain,x","http://a b/"}.Any(u=>BrowserWindow.WebAddress(u,out _)),
            "manual HTTP(S) links allow ports and local addresses without exposing native schemes or credentials");
        store.BrowserPreference("builtInBrowser",false);
        store.RecordBrowser(false,"Expired","https://www.example.org/",DateTimeOffset.UtcNow.AddDays(-91));
        store.RecordBrowser(false,"Visit","https://www.example.org/visit");
        store.BrowserPreference("recordHistory",false);
        store.RecordBrowser(false,"Disabled","https://www.example.org/disabled");
        store.BrowserPreference("askDownload",true);
        var savedBrowser=new Store(store.Root);
        Check(!savedBrowser.Config.BuiltInBrowser&&savedBrowser.Config.Browser.AskDownload&&
            savedBrowser.BrowserRecords(false).Single().Name=="Visit","persist browser choices, expire visits and pause logging");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(store.Root,"visits.bin"))).Contains("example.org"),"browser records are encrypted on disk");
        var path=Path.Combine(root,"sample.txt");
        File.WriteAllText(path,"fixture");
        Check(BrowserWindow.DownloadPath(root,@"..\other\sample.txt")==Path.Combine(root,"sample (1).txt"),"download uses the configured folder without overwriting files");
        store.RecordBrowser(true,"sample.txt",path);
        store.RemoveBrowser(false,"*");
        Check(store.BrowserRecords(false).Length==0&&store.RemoveBrowser(true,store.BrowserRecords(true).Single().Id).Length==0&&File.Exists(path),
            "clearing history and removing a download record leave files intact");
        try{DesktopActions.Apply("nonexistent","focus");throw new Exception("Window ID was not checked");}
        catch(InvalidOperationException){Console.WriteLine("OK ignore stale desktop handles");}
        if(Type.GetTypeFromProgID("SAPI.SpVoice")!=null){
            var speech=new Speech();
            Check(speech.Voices().All(s=>s.Length>0)&&!speech.Playing,"enumerate system speech voices without playing audio");
        }
    }
}
