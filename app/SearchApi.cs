using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Prism;

// Fixed endpoints only. MCP tools/call transports the public query, never the conversation.
internal static class SearchApi {
    const int Limit=SearchService.Limit;
    static readonly TimeSpan ProviderPause=TimeSpan.FromMinutes(15);
    static readonly string UserAgent="Prism/"+typeof(SearchApi).Assembly.GetName().Version!.ToString(3);

    internal static HttpRequestMessage Request(SearchSource source,string query,Settings config){
        HttpRequestMessage Post(string url,object payload,bool mcp=false){
            var req=new HttpRequestMessage(HttpMethod.Post,url){Content=JsonContent.Create(payload)};
            req.Headers.UserAgent.ParseAdd(UserAgent);
            req.Headers.Accept.ParseAdd(mcp?"application/json, text/event-stream":"application/json");
            return req;
        }
        HttpRequestMessage Call(string url,string name,object args)=>Post(url,
            new{jsonrpc="2.0",id=1,method="tools/call",@params=new{name,arguments=args}},true);

        var key=source.Keyed?config.Secret(source.Id):"";
        if(source.Keyed){
            if(string.IsNullOrEmpty(key))throw new InvalidDataException(T("未配置搜索密钥。","No search key configured."));
            if(source.Id=="exa"){
                var req=Post("https://api.exa.ai/search",new{query,numResults=Limit,contents=new{text=new{maxCharacters=800}}});
                req.Headers.Add("x-api-key",key);
                return req;
            }
            if(source.Id!="tavily")throw new InvalidOperationException(T("未知的搜索服务。","Unknown search service."));
        }
        switch(source.Id){
            case "exa":return Call("https://mcp.exa.ai/mcp","web_search_exa",new{query,numResults=Limit});
            case "firecrawl":return Call("https://mcp.firecrawl.dev/v2/mcp","firecrawl_search",new{query,limit=Limit});
            case "parallel":return Call("https://search.parallel.ai/mcp","web_search",new{objective=query,search_queries=new[]{query}});
            case "tinyfish":{
                var req=Call("https://agent.tinyfish.ai/mcp","search",new{query});
                req.Headers.Add("X-TinyFish-Access-Mode","keyless");
                return req;
            }
            case "tavily":{
                var req=Post("https://api.tavily.com/search",new{query,search_depth="basic",max_results=Limit});
                req.Headers.Add("X-Client-Name","prism");
                if(source.Keyed)req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
                else req.Headers.Add("X-Tavily-Access-Mode","keyless");
                return req;
            }
            default:throw new InvalidOperationException(T("未知的搜索服务。","Unknown search service."));
        }
    }

    public static async Task<List<WebHit>> Search(SearchSource source,string query,Settings config,CancellationToken ct){
        using var req=Request(source,query,config);
        using var response=await WebTools.Client.SendAsync(req,ct);
        if((int)response.StatusCode==429)throw SearchFailure.Limited(response);
        if((int)response.StatusCode is 401 or 402 or 403)throw new SearchFailure(T("授权或额度不可用","No access or quota available"),ProviderPause);
        response.EnsureSuccessStatusCode();
        var body=await response.Content.ReadAsStringAsync(ct);
        ct.ThrowIfCancellationRequested();
        return Parse(source,body);
    }

    // Streamable HTTP may deliver JSON directly or as a sequence of SSE events.
    // Ignore notifications and requests, and accept only the response to our call.
    static IEnumerable<string> Frames(string body){
        if(body.TrimStart().StartsWith('{')){
            yield return body;
            yield break;
        }
        using var reader=new StringReader(body);
        var data=new StringBuilder();
        while(reader.ReadLine() is { } line){
            if(line.StartsWith("data:",StringComparison.Ordinal)){
                if(data.Length>0)data.Append('\n');
                data.Append(line.AsSpan(5).TrimStart());
            }else if(line.Length==0&&data.Length>0){
                yield return data.ToString();
                data.Clear();
            }
        }
        if(data.Length>0)yield return data.ToString();
    }

    static JsonElement McpResult(string body){
        foreach(var payload in Frames(body)){
            if(!payload.TrimStart().StartsWith('{'))continue;
            var frame=JsonSerializer.Deserialize<JsonElement>(payload);
            if(frame.Get("method").ValueKind!=JsonValueKind.Undefined||frame.N("id")!=1&&frame.S("id")!="1")continue;
            var result=frame.Get("result");
            if(frame.Get("error").ValueKind==JsonValueKind.Object||result.Get("isError").ValueKind==JsonValueKind.True)
                throw new SearchFailure(T("服务返回错误","Service error"),ProviderPause);
            if(result.ValueKind==JsonValueKind.Object)return result;
        }
        throw new InvalidDataException(T("搜索响应不完整。","Incomplete search response."));
    }

    static void Add(List<WebHit> hits,string url,string title,string snippet){
        url=url.Trim();
        if(hits.Count>=Limit||!PublicSearch.IsWeb(url)||url.Any(char.IsControl)||hits.Any(hit=>hit.Url==url))return;
        static string Clean(string text,int size){
            var value=Regex.Replace(text,@"\s+"," ").Trim();
            if(value.Length<=size)return value;
            return value[..(char.IsHighSurrogate(value[size-1])?size-1:size)];
        }
        var label=Clean(title,160);
        hits.Add(new(label is "" or "N/A"?new Uri(url).Host:label,url,Clean(snippet,800)));
    }

    static void ExaText(string text,List<WebHit> hits){
        foreach(var block in Regex.Split(text.ReplaceLineEndings("\n"),@"\n(?:[ \t]*\n)*(?:---[ \t]*\n\s*|(?=Title:[^\n]+\nURL:))",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(200))){
            if(hits.Count>=Limit)break;
            var url="";var title="";var excerpt="";
            using var lines=new StringReader(block);
            while(lines.ReadLine() is { } line){
                if(line.StartsWith("URL:"))url=line[4..].Trim();
                else if(line.StartsWith("Title:"))title=line[6..].Trim();
                else if(line.StartsWith("Highlights:")||line.StartsWith("Text:")){
                    excerpt=line[(line.IndexOf(':')+1)..]+"\n"+lines.ReadToEnd();
                    break;
                }
            }
            Add(hits,url,title,excerpt);
        }
    }
    static void Results(string id,JsonElement root,List<WebHit> hits){
        if(root.Get("success").ValueKind==JsonValueKind.False||root.Get("error").ValueKind is JsonValueKind.Object or JsonValueKind.String)
            throw new SearchFailure(T("服务返回错误","Service error"),ProviderPause);
        var items=root.Get("results");
        if(id=="firecrawl"){
            var data=root.Get("data");
            items=data.ValueKind==JsonValueKind.Array?data:data.Get("web");
            if(items.ValueKind!=JsonValueKind.Array)items=root.Get("web");
        }
        foreach(var item in items.Rows()){
            if(hits.Count>=Limit)break;
            var excerpt=id switch {
                "exa"=>item.S("text"),"tinyfish"=>item.S("snippet"),"firecrawl"=>item.S("description"),
                "parallel"=>string.Join(" ",item.Get("excerpts").Rows().Where(e=>e.ValueKind==JsonValueKind.String).Select(e=>e.GetString())),
                _=>item.S("content")
            };
            Add(hits,item.S("url"),item.S("title"),excerpt);
        }
    }
    internal static List<WebHit> Parse(SearchSource source,string body){
        var hits=new List<WebHit>();
        if(source.Keyed||source.Id=="tavily"){
            Results(source.Id,JsonSerializer.Deserialize<JsonElement>(body),hits);
            return hits;
        }
        var result=McpResult(body);
        Results(source.Id,result.Get("structuredContent"),hits);
        if(hits.Count>0)return hits;
        foreach(var part in result.Get("content").Rows()){
            if(hits.Count>=Limit)break;
            var text=part.S("text").Trim();
            if(source.Id=="exa")ExaText(text,hits);
            else if(text.StartsWith('{'))Results(source.Id,JsonSerializer.Deserialize<JsonElement>(text),hits);
        }
        return hits;
    }
}
