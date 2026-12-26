using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Net.Sockets;

namespace Prism;

internal sealed record WebHit(string Title,string Url,string Snippet);

internal static partial class WebTools {
    // Fetch only public destinations. Check the actual addresses used by the socket, including on redirects.
    internal static bool Public(IPAddress address){
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
        if(IPAddress.IsLoopback(address))return false;
        var a=address.GetAddressBytes();
        if(a.Length==16)return a[0] is >=0x20 and <=0x3f && !(a[0]==0x20&&a[1] is 0x01 or 0x02);
        return a[0] is not (0 or 10 or 127) && a[0]<224 &&
            !(a[0]==100&&a[1] is >=64 and <=127)&&!(a[0]==192&&a[1] is 0 or 168)&&
            !(a[0]==198&&a[1] is 18 or 19)&&!(a[0]==169&&a[1]==254)&&!(a[0]==172&&a[1] is >=16 and <=31);
    }
    public static Uri Address(string text,bool allowHttp=false){
        if(text.Length>2048||!Uri.TryCreate(text,UriKind.Absolute,out var u)||(u.Scheme!="https"&&!(allowHttp&&u.Scheme=="http"))||!u.IsDefaultPort||
           u.HostNameType!=UriHostNameType.Dns||!u.Host.Contains('.')||u.UserInfo!=""||u.IsLoopback||u.IdnHost.EndsWith(".local"))
            throw new InvalidDataException(allowHttp?T("仅支持公开 HTTP(S) 网址和默认端口。","Use a public HTTP(S) address with the default port."):T("只允许读取公开的 HTTPS 网页。","Only public HTTPS pages can be read."));
        return u;
    }
    static async ValueTask<Stream> Connect(SocketsHttpConnectionContext ctx,CancellationToken ct) {
        foreach(var ip in await Dns.GetHostAddressesAsync(ctx.DnsEndPoint.Host,ct)){
            if(!Public(ip))continue;
            var socket=new Socket(ip.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
            try{await socket.ConnectAsync(ip,ctx.DnsEndPoint.Port,ct);return new NetworkStream(socket,true);}
            catch(SocketException){socket.Dispose();}
            catch{socket.Dispose();throw;}
        }
        throw new HttpRequestException(T("无法连接公网地址。","Could not reach the public address."));
    }
    internal static readonly HttpClient Client=PublicClient(12);
    static readonly HttpClient ApiClient=PublicClient(120);
    static HttpClient PublicClient(int seconds)=>new(new SocketsHttpHandler{
        AutomaticDecompression=DecompressionMethods.All,AllowAutoRedirect=false,UseCookies=false,UseProxy=false,
        ConnectCallback=Connect,ConnectTimeout=TimeSpan.FromSeconds(5)
    }){Timeout=TimeSpan.FromSeconds(seconds),MaxResponseContentBufferSize=2_000_000};

    internal static string Article(string html){
        const RegexOptions flags=RegexOptions.IgnoreCase|RegexOptions.Singleline|RegexOptions.CultureInvariant;
        var timeout=TimeSpan.FromMilliseconds(400);
        string Strip(string s,string regex)=>Regex.Replace(s,regex," ",flags,timeout);
        html=Strip(html,@"<!--.*?-->");
        html=Strip(html,@"<(script|style|svg|noscript|nav|footer|head|aside|form|template|iframe)\b[^>]*>.*?</\1\s*>");
        html=Strip(html,"""<(div|ul|section)\b[^>]*\b(?:class|id|role)\s*=\s*["'][^"']*\b(?:navigation|nav|menu|sidebar|breadcrumb|footer|copyright|related|recommend|share|advertisement|ad-list)\b[^"']*["'][^>]*>.*?</\1\s*>""");
        // Prefer the longest main story over site chrome. Keep inline links
        // inside paragraphs, remove standalone runs of navigation links.
        foreach(var tag in new[]{"article","main"}){
            var match=Regex.Matches(html,@"<"+tag+@"\b[^>]*>(.*?)</"+tag+@"\s*>",flags,timeout)
                .OrderByDescending(m=>m.Groups[1].Length).FirstOrDefault();
            if(match==null)continue;
            html=match.Groups[1].Value;break;
        }
        html=Strip(html,@"(?:<a\b[^>]*>[^<]{0,90}</a>\s*(?:[|·•/]\s*)?){5,}");
        return WebUtility.HtmlDecode(Strip(html,@"<[^>]+>"));
    }

    public static async Task<string> Read(Uri address,CancellationToken ct){
        using var req=new HttpRequestMessage(HttpMethod.Get,address);
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) Prism/0.3");
        using var r=await Client.SendAsync(req,ct);
        if((int)r.StatusCode is >=300 and <400)throw new InvalidDataException(T("页面发生跳转，请用最终网址重新请求读取。","The page redirected. Request its final URL directly."));
        r.EnsureSuccessStatusCode();
        if(r.Content.Headers.ContentType?.MediaType is not ("text/html" or "text/plain" or "application/xhtml+xml" or "application/json" or "text/markdown"))
            throw new InvalidDataException(T("此网址未返回可读取的文本。","No readable text returned."));
        string data=await r.Content.ReadAsStringAsync(ct);
        if(r.Content.Headers.ContentType?.MediaType?.Contains("html")==true)data=Article(data);
        data=Regex.Replace(data,@"\s+"," ").Trim();
        if(data.Length==0)throw new InvalidDataException(T("网页没有可读取的正文。","No readable page content."));
        return data;
    }
}

internal static class PublicSearch {
    internal static Action<string>? Diagnostic {get;set;}
    static readonly HttpClient web=new(new SocketsHttpHandler{
        AutomaticDecompression=DecompressionMethods.All,UseCookies=false,UseProxy=false,AllowAutoRedirect=false,
        ConnectTimeout=TimeSpan.FromSeconds(4)
    }){Timeout=TimeSpan.FromSeconds(7),MaxResponseContentBufferSize=2_000_000};
    static readonly string[] origins=["https://html.duckduckgo.com/html/?q=","https://lite.duckduckgo.com/lite/?q=","https://cn.bing.com/search?q=","https://www.bing.com/search?q="];
    public static async Task<List<WebHit>> Search(string query,string provider,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(16));
        foreach(var origin in provider=="bing"?origins[2..]:origins[..2]){
            bool ddg=origin.Contains("duckduckgo");
            if(stop.IsCancellationRequested)break;
            try{
                using var request=new HttpRequestMessage(HttpMethod.Get,origin+Uri.EscapeDataString(query));
                request.Headers.TryAddWithoutValidation("User-Agent","Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                request.Headers.TryAddWithoutValidation("Accept-Language",English?"en-US,en;q=0.8":"zh-CN,zh;q=0.9,en;q=0.6");
                using var response=await web.SendAsync(request,stop.Token);
                Diagnostic?.Invoke("Search provider "+origin+" HTTP "+(int)response.StatusCode);
                if((int)response.StatusCode==429||ddg&&(int)response.StatusCode==202)
                    throw SearchFailure.Limited(response,ddg?120:60);
                if(!response.IsSuccessStatusCode)continue;
                string page=await response.Content.ReadAsStringAsync(stop.Token);
                var hits=await Task.Run(()=>Parse(page,origin.Contains("bing.com")),stop.Token);
                Diagnostic?.Invoke($"Page {page.Length} links {hits.Count}");
                if(hits.Count==0)continue;
                return hits;
            }catch(Exception ex)when(ex is HttpRequestException or OperationCanceledException or RegexMatchTimeoutException or InvalidOperationException){Diagnostic?.Invoke(ex.GetType().Name);}
        }
        ct.ThrowIfCancellationRequested();
        return [];
    }
    static Regex Rx(string pattern)=>new(pattern,RegexOptions.IgnoreCase|RegexOptions.Singleline,TimeSpan.FromMilliseconds(300));
    static readonly Regex Links=Rx("""<a\b(?<attr>[^>]*\bclass\s*=\s*["'][^"']*\b(?:result__a|result-link)\b[^"']*["'][^>]*)>(?<title>.*?)</a>""");
    static readonly Regex Bing=Rx("""<li\b[^>]*\bclass=["']b_algo\b[^>]*>.*?<h2\b[^>]*>\s*<a\b(?<attr>[^>]*)>(?<title>.*?)</a>""");
    static readonly Regex UrlAttr=Rx("""\bhref\s*=\s*["']([^"']+)["']""");
    static readonly Regex Excerpt=Rx("""<(?:a|td|div)\b[^>]*class=["'][^"']*result(?:__|-|_)snippet[^"']*["'][^>]*>(.*?)</(?:a|td|div)>""");
    static readonly Regex ResultBoundary=Rx("""</li\s*>|<(?:div|li)\b[^>]*class=["'](?:result\s|result["']|b_algo\b)""");
    static readonly Regex Para=Rx(@"<p\b[^>]*>(.*?)</p>");
    static readonly Regex Tag=Rx("<[^>]*>");
    static string Plain(string html,int cap){
        var text=Regex.Replace(WebUtility.HtmlDecode(Tag.Replace(html," ")),@"\s+"," ").Trim();
        return text[..Math.Min(cap,text.Length)];
    }
    public static bool IsWeb(string link)=>link.Length<=2048&&Uri.TryCreate(link,UriKind.Absolute,out var u)&&
        u.Scheme is "https" or "http" && u.HostNameType==UriHostNameType.Dns&&u.Host.Contains('.')&&!u.IsLoopback&&u.UserInfo=="";
    static string Destination(string value){
        var url=WebUtility.HtmlDecode(value);
        if(url.StartsWith("//"))url="https:"+url;
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri))return "";
        string host=uri.Host;
        if(host=="duckduckgo.com"||host.EndsWith(".duckduckgo.com"))return HttpUtility.ParseQueryString(uri.Query)["uddg"]??"";
        if(host.EndsWith(".bing.com")&&uri.AbsolutePath.StartsWith("/ck/")){
            string u=HttpUtility.ParseQueryString(uri.Query)["u"]??"";
            if(!u.StartsWith("a1"))return "";
            var code=u[2..].Replace('-','+').Replace('_','/');
            try{return Encoding.UTF8.GetString(Convert.FromBase64String(code.PadRight((code.Length+3)/4*4,'=')));}
            catch(FormatException){return "";}
        }
        return url;
    }
    internal static List<WebHit> Parse(string page,bool bing){
        List<WebHit> hits=[];
        var matches=(bing?Bing:Links).Matches(page).Take(24).ToArray();
        for(int i=0;i<matches.Length&&hits.Count<SearchService.Limit;i++){
            var m=matches[i];
            var url=Destination(UrlAttr.Match(m.Groups["attr"].Value).Groups[1].Value);
            string title=Plain(m.Groups["title"].Value,140);
            if(!IsWeb(url)||title.Length==0||hits.Any(x=>x.Url==url))continue;
            int start=m.Index+m.Length,end=i+1<matches.Length?matches[i+1].Index:page.Length;
            string fragment=page.Substring(start,Math.Min(end-start,8000));
            var boundary=ResultBoundary.Match(fragment);
            if(boundary.Success)fragment=fragment[..boundary.Index];
            string snippet=(bing?Para:Excerpt).Match(fragment).Groups[1].Value;
            hits.Add(new(title,url,Plain(snippet,320)));
        }
        return hits;
    }
}
