using System.Text;
using System.Text.Json;

namespace Prism;

internal static class ContextBudget {
    // External APIs have no shared tokenizer. Estimate the structured input only,
    // without charging the base64 payload as text. Leave headroom for the template.
    public static long Estimate(JsonElement node){
        if(node.ValueKind==JsonValueKind.String){
            var s=node.GetString()!;
            if(s.StartsWith("data:image/"))return 2048;
            return 1+(Encoding.UTF8.GetByteCount(s)+1L)/2;
        }
        if(node.ValueKind==JsonValueKind.Array)return node.EnumerateArray().Sum(Estimate);
        if(node.ValueKind!=JsonValueKind.Object)return 1;
        if(node.S("type")=="base64"&&node.S("media_type").StartsWith("image/"))return 2048;
        return 6+node.EnumerateObject().Sum(field=>2+Estimate(field.Value));
    }
    // Mirrors Strata's agent/profile.mjs. A small per-chat window still needs
    // room for history, even if its capacity falls below the usual reply budget.
    public static long Threshold(long window,RemoteModel? remote,JsonElement prefs){
        double Fraction(string key,double fallback,double min,double max)=>
            prefs.Get(key) is {ValueKind:JsonValueKind.Number} n&&n.TryGetDouble(out var v)&&v>=min&&v<=max?v:fallback;
        var ratio=Fraction("thresholdRatio",.8,.1,.99);
        var spare=Fraction("headroomFraction",.125,0,.5);
        long reply=remote==null?Math.Clamp((long)(window*.3),4096,32768)
            :Math.Min(remote.MaxOutput>0?remote.MaxOutput:32768,Math.Min(window-Math.Min(4096,window/4),Math.Max(32768,window/2)));
        reply=Math.Min(reply,window/2);
        var headroom=Math.Clamp((long)((window-reply)*spare),512,65536);
        return Math.Max(1,Math.Min((long)(window*ratio),window-reply-headroom));
    }

    public static async Task<(Dictionary<string,object> Request,int Omitted,bool Compress)> Fit(
        Func<int,int,Dictionary<string,object>> make,int[] starts,int output,long window,
        Func<object,CancellationToken,Task<JsonElement>>? tokenize,CancellationToken ct,long threshold=0,bool forceCap=true){
        if(window<=0)return (make(0,output),0,false);
        long budget=window;
        async Task<long> Space(int at){
            ct.ThrowIfCancellationRequested();
            var request=make(starts[at],0);
            if(tokenize==null)return budget-Estimate(JsonSerializer.SerializeToElement(request))-64;
            var stats=await tokenize(request,ct);
            if(stats.N("limit")>0)budget=Math.Min(budget,stats.N("limit"));
            // The local API gateway can add template delimiters after /tokenize.
            // Leave a small margin when enforcing the request and output sizes.
            return budget-stats.N("count")-64;
        }
        var room=await Space(0);
        long reserve=Math.Min(output>0?output:1024,Math.Clamp(budget/8,64,1024));
        if(threshold>0&&(budget-room>=threshold||room<reserve))return (new(),0,true);
        int at=0;
        if(room<reserve&&starts.Length>1){
            // Drop whole older turns only. Keep the current user input and all pending tool results.
            int bad=0,good=starts.Length-1;
            room=await Space(good);
            while(good-bad>1&&room>=reserve){
                int mid=(bad+good)/2;
                var space=await Space(mid);
                if(space>=reserve){good=mid;room=space;}else bad=mid;
            }
            at=good;
        }
        if(room<=0)throw new InvalidOperationException(T("当前输入和工具内容超出本轮可用空间，请调大对话上下文或缩短消息和附件。","The input and tool results exceed the available space. Increase the context or shorten messages and attachments."));
        var maximum=output==0&&!forceCap?0:(int)Math.Min(output>0?output:int.MaxValue,room);
        return (make(starts[at],maximum),at,false);
    }
}
