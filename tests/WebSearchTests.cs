using System.Net;
using System.Net.Http;
using System.IO;
using System.Text.Json;
using Prism;

internal static class WebSearchTests {
    sealed class Clock:TimeProvider {
        public DateTimeOffset Now=DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow()=>Now;
    }
    static void Check(bool ok,string note){
        if(!ok)throw new Exception(note);
        Console.WriteLine("OK "+note);
    }
    static string Rpc(object result)=>JsonSerializer.Serialize(new{jsonrpc="2.0",id=1,result});
    static object[] Text(string text)=>[new{type="text",text}];
    static void Parsing(){
        var clean=WebTools.Article("""<header>Other</header><article><h1>News</h1><p>Body</p><div class="related">spam</div></article><footer>end</footer>""");
        Check(clean.Contains("News")&&clean.Contains("Body")&&!clean.Contains("spam")&&!clean.Contains("Other"),"article excludes header and nearby recommendations");
        var adjacent=PublicSearch.Parse("""<li class="b_algo"><h2><a href="https://example.org/1">One</a></h2></li><li><p>Wrong</p></li>""",true);
        Check(adjacent.Single().Snippet=="","a missing snippet never borrows text from another result");
        var blocks=SearchApi.Parse(new("exa"),Rpc(new{content=Text("Title: One\nURL: https://example.org/1\nText: A\nTitle: Two\nURL: https://example.org/2\nText: B")}));
        Check(blocks.Count==2&&blocks[0].Snippet=="A"&&blocks[1].Snippet=="B","adjacent plain results have independent titles and snippets");
        string sse="event: message\r\ndata: {\"id\":1,\"method\":\"notice\"}\r\n\r\ndata: {\"id\":2,\"error\":{}}\r\n\r\ndata: ";
        string payload=string.Join("\n\n---\n\n",Enumerable.Range(0,11).Select(i=>
            $"Title: T{i}\nURL: https://example.org/{i}\nPublished: N/A\nHighlights:\n line 1\nline 2"));
        var exa=SearchApi.Parse(new("exa"),sse+Rpc(new{content=Text(payload)}));
        Check(exa.Count==8&&exa[0].Snippet=="line 1 line 2"&&exa[7].Title=="T7","Exa SSE, event selection and 8-result ceiling");
        var data=new{web=new[]{new{url="https://example.org/",title="Example",description="Homepage"}}};
        var fire=SearchApi.Parse(new("firecrawl"),sse+Rpc(new{content=Text(JsonSerializer.Serialize(new{data}))}));
        Check(fire.Single().Snippet=="Homepage","Firecrawl JSON embedded in SSE");
        var parallel=new{results=new[]{new{url="https://example.org/",title="Example",excerpts=new[]{"one","two"}}}};
        Check(SearchApi.Parse(new("parallel"),Rpc(new{structuredContent=parallel})).Single().Snippet=="one two","Parallel structured excerpts");
        var tiny=JsonSerializer.Serialize(new{results=new[]{new{url="https://example.org/",title="Example",snippet="Tiny"}}});
        Check(SearchApi.Parse(new("tinyfish"),Rpc(new{content=Text(tiny)})).Single().Snippet=="Tiny","TinyFish JSON text");
        var raw=JsonSerializer.Serialize(new{results=new[]{"file:///C:/","http://localhost/","https://example.org/","https://example.org/"}.Select(url=>
            new{url,title="Test",content="Tavily",text="Exa"})});
        Check(SearchApi.Parse(new("tavily"),raw).Single().Snippet=="Tavily"&&SearchApi.Parse(new("exa",true),raw).Single().Snippet=="Exa","REST responses reject unsafe and duplicate links");
        bool failed=false;
        try{SearchApi.Parse(new("exa"),Rpc(new{isError=true,content=Text("private provider error")}));}
        catch(SearchFailure e){failed=!e.Message.Contains("private")&&e.Pause.TotalMinutes==15;}
        Check(failed,"HTTP 200 MCP tool error puts the provider on cooldown without echoing its content");
        using var rate=new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        Check(SearchFailure.Limited(rate).Pause.TotalSeconds==60,"429 defaults to 60 seconds");
        rate.Headers.RetryAfter=new(TimeSpan.FromSeconds(37));
        Check(SearchFailure.Limited(rate).Pause.TotalSeconds==37,"429 respects Retry-After");
        for(int i=0;i<2;i++){
            var html=string.Concat(Enumerable.Range(0,12).Select(n=>i==0
                ?$"<li class=\"b_algo\"><h2><a href=\"https://example.org/{n}\">Example</a></h2><p>desc</p></li>"
                :$"<a class=\"result__a\" href=\"https://example.org/{n}\">Example</a>"));
            Check(PublicSearch.Parse(html,i==0).Count==8,"fallback result ceiling "+(i==0?"Bing":"DuckDuckGo"));
        }
    }

    public static async Task Verify(string root){
        Parsing();
        var config=new Settings();
        config.SetSecret("exa","test-exa");config.SetSecret("tavily","test-tavily");
        foreach(var id in new[]{"exa","tavily","tinyfish","firecrawl","parallel"}){
            using var msg=SearchApi.Request(new(id),"demo",config);
            var body=await msg.Content!.ReadAsStringAsync();
            Check(!msg.Headers.Contains("Authorization")&&!msg.Headers.Contains("x-api-key")&&!body.Contains("test-")&&
                  msg.RequestUri!.Query==""&&body.Contains("demo"),id+" keyless request omits credentials");
        }
        using var auth=SearchApi.Request(new("tavily",true),"test",config);
        using var keyed=SearchApi.Request(new("exa",true),"test",config);
        Check(auth.Headers.Authorization?.Parameter=="test-tavily"&&!auth.Headers.Contains("X-Tavily-Access-Mode")&&
            keyed.Headers.GetValues("x-api-key").Single()=="test-exa","optional credentials stay on their dedicated routes");

        var clock=new Clock();
        var calls=new List<SearchSource>();
        var yes=Task.FromResult<List<WebHit>>([new("Example","https://example.org/","text")]);
        var empty=Task.FromResult<List<WebHit>>([]);
        var ct=CancellationToken.None;
        var mode=0;
        var cache=Path.Combine(root,"test-cooldowns.json");
        SearchService Start()=>new((source,_,_,_)=>{
            calls.Add(source);
            if(mode==1&&calls.Count==1)throw new SearchFailure("limited",TimeSpan.FromSeconds(40));
            if(mode==2)return source.Id=="duckduckgo"?yes:empty;
            if(mode==3&&source.Id!="bing")throw new HttpRequestException();
            return yes;
        },clock,cache);
        var service=Start();
        var first=(await service.Find("a","first",config,ct)).Source;
        Check(calls.Count==1&&!first.PublicPage&&!first.Keyed&&(await service.Find("a","second",config,ct)).Source==first,"successful keyless provider is reused in the same chat");
        calls.Clear();mode=1;
        var next=(await service.Find("a","third",config,ct)).Source;
        Check(next!=first&&calls.Count==2&&calls[0]==first&&!next.Keyed,"failover picks a new keyless source");
        calls.Clear();mode=0;
        Check((await service.Find("a","again",config,ct)).Source==next,"session remembers replacement");
        calls.Clear();mode=2;
        await service.Find("b","fourth",config,ct);
        Check(!calls.Contains(first)&&calls.Take(4).Distinct().Count()==4&&calls.Count==8,"cooldown shared with other conversations");
        clock.Now+=TimeSpan.FromSeconds(39);
        service=Start();
        calls.Clear();
        await service.Find("c","no early retry",config,ct);
        Check(!calls.Contains(first)&&calls.Count==8,"restart keeps remaining cooldown across chats");
        clock.Now+=TimeSpan.FromSeconds(1);
        calls.Clear();
        await service.Find("b","fifth",config,ct);
        Check(calls.Count==9&&calls.Take(5).All(s=>!s.Keyed&&!s.PublicPage)&&calls.Take(5).Distinct().Count()==5&&
            calls.Skip(5).SequenceEqual(new SearchSource[]{new("exa",true),new("tavily",true),new("bing"),new("duckduckgo")}),
            "after recovery all five keyless providers precede credentials and both final fallbacks");
        calls.Clear();mode=3;
        Check((await service.Find("b","no key",new Settings(),ct)).Source.Id=="bing"&&calls.Count==6&&calls.All(c=>!c.Keyed),"missing credentials are skipped");
        calls.Clear();mode=0;
        Check((await service.Find("b","retry",config,ct)).Source==new SearchSource("exa",true),"separate cooldowns for keyed and keyless access");
        var cancel=new CancellationTokenSource();
        int tries=0;
        var interrupted=new SearchService((_,_,_,token)=>{tries++;cancel.Cancel();token.ThrowIfCancellationRequested();return empty;},clock);
        try{await interrupted.Find("a","cancel",config,cancel.Token);throw new Exception("cancellation lost");}
        catch(OperationCanceledException){Check(tries==1,"cancellation stops without trying another provider");}
    }
    // Explicit opt-in only. Send one public test phrase per service without any key.
    public static async Task Live(){
        foreach(string id in new[]{"exa","firecrawl","parallel","tinyfish","tavily"}){
            try{
                var hits=await SearchApi.Search(new(id),"OpenCode web search documentation",new Settings(),CancellationToken.None);
                Console.WriteLine($"live {id} hits={hits.Count}, with excerpts={hits.Count(h=>h.Snippet.Length>0)}");
                Check(hits.Count<=8,"live "+id+" limit");
            }catch(SearchFailure e){Console.WriteLine($"live {id} cooldown {e.Pause.TotalSeconds:N0}s");}
            catch(Exception e)when(e is HttpRequestException or TaskCanceledException){Console.WriteLine($"live {id} unavailable {e.GetType().Name}");}
        }
    }
}
