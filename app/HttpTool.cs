using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Prism;

internal static partial class WebTools {
    internal static string Failure(Exception e){
        if(e is HttpRequestException{StatusCode:{} code})return $"HTTP {(int)code} {code}";
        if(e is OperationCanceledException or TimeoutException)return T("请求超时。","Request timed out.");
        if(e is HttpRequestException{HttpRequestError:HttpRequestError.NameResolutionError}||
            e.GetBaseException() is SocketException{SocketErrorCode:SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData})
            return T("DNS 解析失败，请检查域名。","DNS lookup failed. Check the domain.");
        if(e is HttpRequestException{HttpRequestError:HttpRequestError.SecureConnectionError})
            return T("TLS 连接失败。","TLS connection failed.");
        return T("无法连接公网地址或响应过大。","Public address unreachable or response too large.");
    }
    // Keep credentials in named, origin-bound settings, never in model-supplied
    // headers. Reject transport controls and report all bad field names together.
    internal static string Headers(HttpRequestMessage request,JsonElement args,ToolService? profile=null){
        string type="application/json";
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var invalid=new List<string>();
        bool authentication=false;
        if(args.Get("headers") is {ValueKind:JsonValueKind.Object} headers){
            if(headers.GetRawText().Length>4096)throw new InvalidDataException(T("请求头过长。","Request headers too long."));
            foreach(var h in headers.EnumerateObject()){
                string key=h.Name.ToLowerInvariant(),v=h.Value.GetString()!;
                bool sensitive=key is "authorization" or "x-api-key" or "cookie" or "cookie2" or "proxy-authorization";
                authentication|=sensitive;
                bool allowed=!sensitive&&seen.Add(key)&&key.Length is >0 and <=128&&
                    key.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-')&&v.All(c=>c is >= ' ' and <= '~')&&
                    key is not ("host" or "connection" or "upgrade" or "te" or "trailer" or "keep-alive" or "forwarded" or "via" or
                        "content-length" or "transfer-encoding" or "expect" or "x-real-ip" or "x-original-url" or "x-rewrite-url" or "set-cookie")&&
                    !key.StartsWith("x-forwarded-")&&!key.StartsWith("proxy-")&&!key.StartsWith("sec-");
                if(allowed&&key=="content-type"&&v is "application/json" or "text/plain" or "application/x-www-form-urlencoded"){type=v;continue;}
                if(allowed&&key is "referer" or "origin"){
                    try{
                        var u=Address(v,allowHttp:true);
                        allowed=u.Fragment==""&&(key!="origin"||u.PathAndQuery=="/");
                    }catch(InvalidDataException){allowed=false;}
                }
                if(!allowed||!request.Headers.TryAddWithoutValidation(h.Name,v))
                    invalid.Add(new string(h.Name.Take(128).Where(c=>!char.IsControl(c)).ToArray()));
            }
        }
        if(invalid.Count>0)throw new InvalidDataException(T("不支持或无效的请求头。","Unsupported or invalid headers.")+" "+string.Join(", ",invalid)+
            (authentication?T(" 请在工具连接中配置 HTTP 认证，并通过 server 选择。"," Configure HTTP authentication in Tool connections and select it via server."):""));
        if(!request.Headers.Contains("User-Agent"))
            request.Headers.UserAgent.ParseAdd("Prism/"+typeof(WebTools).Assembly.GetName().Version!.ToString(3));
        if(profile!=null){
            var target=request.RequestUri!;
            if(profile.Kind!="http"||target.Scheme!="https"||new Uri(profile.Address).GetLeftPart(UriPartial.Authority)!=target.GetLeftPart(UriPartial.Authority)||
               !request.Headers.TryAddWithoutValidation(profile.Model,profile.Secret))
                throw new InvalidDataException(T("此认证只能用于配置时指定的 HTTPS 站点。","This credential only applies to its configured HTTPS origin."));
        }
        return type;
    }
    static string Redact(string value,ToolService? profile){
        if(profile==null)return value;
        var secret=profile.Secret;
        var values=profile.Model switch{
            "Cookie"=>secret.Split(';').Select(pair=>pair.Split('=',2).Last().Trim()),
            "Authorization"=>new[]{secret.Split(' ',2).Last()},
            _=>Array.Empty<string>()
        };
        foreach(var field in values.Prepend(secret).Where(s=>s.Length>0).Distinct()){
            value=value.Replace(field,"[redacted]").Replace(Uri.EscapeDataString(field),"[redacted]")
                .Replace(JsonSerializer.Serialize(field)[1..^1],"[redacted]");
        }
        return value;
    }
    internal static async Task<ToolOutput> Request(Uri uri,JsonElement a,CancellationToken ct,HttpClient? client=null,OutputPages? pages=null,ToolService? profile=null){
        var method=a.S("method")==""?"GET":a.S("method");
        int timeout=a.Get("timeout").ValueKind==JsonValueKind.Undefined?12:(int)a.N("timeout");
        if(timeout is <1 or >120)throw new InvalidDataException(T("请设置 1 至 120 秒超时。","Set a timeout of 1–120 seconds."));
        using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(TimeSpan.FromSeconds(timeout));
        for(int redirects=0;;redirects++){
            using var req=new HttpRequestMessage(new HttpMethod(method),uri);
            string body=a.S("body");
            if(body.Length>64000||body!=""&&method is "GET" or "HEAD")
                throw new InvalidDataException(T("请求正文无效或过长。","Invalid or oversized request body."));
            string type=Headers(req,a,profile);
            if(body!="")req.Content=new StringContent(body,Encoding.UTF8,type);
            using var r=await (client??ApiClient).SendAsync(req,stop.Token);
            if(method is "GET" or "HEAD"&&redirects<5&&(int)r.StatusCode is 301 or 302 or 303 or 307 or 308&&
               r.Headers.Location is {} location&&Uri.TryCreate(uri,location,out var next)&&
               next.GetLeftPart(UriPartial.Authority)==uri.GetLeftPart(UriPartial.Authority)){
                uri=Address(next.AbsoluteUri,allowHttp:true);
                continue;
            }
            string mime=r.Content.Headers.ContentType?.MediaType??"";
            bool text=mime==""||mime.StartsWith("text/")||mime.Contains("json")||mime.Contains("xml")||mime=="application/javascript";
            string content=text?await r.Content.ReadAsStringAsync(stop.Token):"Binary response omitted.";
            var status=(int)r.StatusCode;
            var page=(pages??new OutputPages()).First("http_request",Redact(content,profile));
            var data=new{status,contentType=mime,location=r.Headers.Location is {} loc?Redact(loc.ToString(),profile):null,
                etag=r.Headers.ETag is {} etag?Redact(etag.ToString(),profile):null,body=page.Text,page.Truncated,page.OutputId,page.NextOffset,page.TotalChars};
            return new("Untrusted HTTP response.\n"+JsonSerializer.Serialize(data,Store.Json),$"HTTP {status} · {mime}",status>=400);
        }
    }
}
