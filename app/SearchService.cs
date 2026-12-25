using System.Text.Json;

namespace Prism;

internal readonly record struct SearchSource(string Id,bool Keyed=false) {
    public string Label=>Id switch {
        "exa"=>"Exa","firecrawl"=>"Firecrawl","tavily"=>"Tavily","parallel"=>"Parallel",
        "tinyfish"=>"TinyFish","bing"=>"Bing","duckduckgo"=>"DuckDuckGo",_=>Id
    };
    public bool PublicPage=>Id is "bing" or "duckduckgo";
    public string Mode=>PublicPage?T("网页搜索","Web search"):Keyed?T("使用密钥","With key"):T("免密钥","Keyless");
}

internal sealed record SearchResult(SearchSource Source,List<WebHit> Hits);

internal sealed class SearchFailure(string message,TimeSpan pause):Exception(message) {
    public TimeSpan Pause=>pause;
    public static SearchFailure Limited(HttpResponseMessage response,int seconds=60){
        var retry=response.Headers.RetryAfter;
        var delay=retry?.Delta??(retry?.Date-DateTimeOffset.UtcNow);
        return new(T("请求受限","Rate limited"),delay>TimeSpan.Zero?delay.Value:TimeSpan.FromSeconds(seconds));
    }
}

// One instance per Prism store. Only the successful keyless source is sticky.
// A fallback must never displace a recovered keyless service on the next search.
internal sealed class SearchService {
    public const int Limit=8;
    static readonly string[] Keyless=["exa","firecrawl","parallel","tavily","tinyfish"];
    static readonly string[] Keyed=["exa","tavily"];
    static readonly string[] Pages=["bing","duckduckgo"];
    public static object Options=>new{limit=Limit,keyless=Keyless,keyed=Keyed,pages=Pages};
    readonly Dictionary<string,string> chosen=new();
    readonly Dictionary<SearchSource,DateTimeOffset> paused=new();
    readonly string? cache;
    // Store just a provider, access mode and UTC expiry. Never persist queries or keys.
    readonly record struct Pause(string Id,bool Keyed,DateTimeOffset Until);
    readonly object gate=new();
    readonly TimeProvider clock;
    readonly Func<SearchSource,string,Settings,CancellationToken,Task<List<WebHit>>> execute;
    public SearchService(string cache):this(Run,TimeProvider.System,cache){}
    internal SearchService(Func<SearchSource,string,Settings,CancellationToken,Task<List<WebHit>>> execute,TimeProvider clock,string? cache=null){
        this.execute=execute;this.clock=clock;this.cache=cache;
        if(cache==null||!File.Exists(cache))return;
        try{
            foreach(var p in JsonSerializer.Deserialize<Pause[]>(File.ReadAllBytes(cache))??[]){
                if(p.Until>clock.GetUtcNow()&&(p.Keyed?Keyed.Contains(p.Id):Keyless.Contains(p.Id)||Pages.Contains(p.Id)))
                    paused[new(p.Id,p.Keyed)]=p.Until;
            }
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){ /* Optional cache. */ }
    }
    void SavePauses(){
        if(cache==null)return;
        try{
            var current=paused.Where(p=>p.Value>clock.GetUtcNow())
                .Select(p=>new Pause(p.Key.Id,p.Key.Keyed,p.Value)).ToArray();
            if(current.Length==0)File.Delete(cache);
            else Store.Write(cache,JsonSerializer.SerializeToUtf8Bytes(current));
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){ /* In-memory deadlines still apply. */ }
    }
    public void Forget(string chatId){lock(gate)chosen.Remove(chatId);}
    public void KeyChanged(string id){lock(gate)if(paused.Remove(new(id,true)))SavePauses();}

    static Task<List<WebHit>> Run(SearchSource source,string query,Settings config,CancellationToken ct)=>
        source.PublicPage?PublicSearch.Search(query,source.Id,ct):SearchApi.Search(source,query,config,ct);

    IEnumerable<SearchSource> Candidates(string chatId,Settings config){
        string? first;
        lock(gate)first=chosen.GetValueOrDefault(chatId);
        if(first!=null)yield return new(first);
        var pool=Keyless.ToArray();
        Random.Shared.Shuffle(pool);
        foreach(var id in pool)if(id!=first)yield return new(id);
        foreach(var id in Keyed)if(config.Keys.ContainsKey(id))yield return new(id,true);
        foreach(var id in Pages)yield return new(id);
    }

    public async Task<SearchResult> Find(string chatId,string query,Settings config,CancellationToken ct){
        var failures=new List<string>();
        foreach(var source in Candidates(chatId,config)){
            ct.ThrowIfCancellationRequested();
            lock(gate){
                if(paused.GetValueOrDefault(source)>clock.GetUtcNow())continue;
                paused.Remove(source);
            }
            void Fail(string reason,TimeSpan delay){
                // Never forward raw response bodies, authentication headers or request URLs to the model.
                failures.Add($"{source.Label}（{source.Mode}）{reason}");
                lock(gate){
                    var until=clock.GetUtcNow()+delay;
                    if(paused.GetValueOrDefault(source)<until){
                        paused[source]=until;
                        SavePauses();
                    }
                }
            }
            try{
                var hits=await execute(source,query,config,ct);
                ct.ThrowIfCancellationRequested();
                if(hits.Count==0){
                    failures.Add(source.Label+T(" 没有结果"," no results"));
                    continue;
                }
                if(!source.Keyed&&!source.PublicPage)lock(gate)chosen[chatId]=source.Id;
                return new(source,hits);
            }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
            catch(SearchFailure e){Fail(e.Message,e.Pause);}
            catch(Exception e)when(e is HttpRequestException or IOException or OperationCanceledException or JsonException or InvalidOperationException or InvalidDataException){
                Fail(e is OperationCanceledException?T("超时","Timed out"):T("请求失败","Request failed"),TimeSpan.FromMinutes(1));
            }
        }
        ct.ThrowIfCancellationRequested();
        var detail=failures.Count==0?T("搜索服务暂时都在冷却中","All search providers are cooling down"):string.Join(T("，",", "),failures);
        throw new InvalidOperationException(detail+T("。请稍后重试。",". Try again later."));
    }
}
