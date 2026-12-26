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
    // Use the full window, matching the percentage displayed in Preferences.
    public static long Threshold(long window,JsonElement prefs){
        var value=prefs.Get("thresholdRatio");
        var ratio=value.ValueKind==JsonValueKind.Number&&value.TryGetDecimal(out var n)&&n is >=.1m and <=.99m?n:.9m;
        return Math.Max(1,(long)Math.Ceiling(window*ratio));
    }
    public static long TemplateMargin(long window)=>Math.Min(64,window/200);

    public static async Task<(Dictionary<string,object> Request,int Omitted,bool Compress,long Input)> Fit(
        Func<int,int,Dictionary<string,object>> make,int[] starts,int output,long window,
        Func<object,CancellationToken,Task<JsonElement>>? tokenize,CancellationToken ct,long threshold=0,bool forceCap=true,bool canSummarize=true){
        if(window<=0){
            var request=make(0,output);
            return (request,0,false,Estimate(JsonSerializer.SerializeToElement(request)));
        }
        long budget=window;
        async Task<long> Count(int at){
            ct.ThrowIfCancellationRequested();
            var request=make(starts[at],0);
            if(tokenize==null)return Estimate(JsonSerializer.SerializeToElement(request));
            var stats=await tokenize(request,ct);
            if(stats.N("limit")>0)budget=Math.Min(budget,stats.N("limit"));
            return stats.N("count");
        }
        // Keep the selected prompt count separate from the template safety margin.
        var input=await Count(0);
        long Room(long tokens)=>budget-tokens-TemplateMargin(budget);
        long reserve=Math.Min(output>0?output:1024,Math.Clamp(budget/8,64,1024));
        if(threshold>0){
            if(canSummarize&&input>=threshold)return (new(),0,true,input);
            // A high explicit threshold trades reply space for input. Do not
            // silently trim a small window to keep a fixed reply allowance.
            reserve=Math.Clamp(budget-threshold-TemplateMargin(budget),1,reserve);
        }
        int at=0;
        if(Room(input)<reserve&&starts.Length>1){
            // Drop whole older turns only. Keep the current user input and all pending tool results.
            int bad=0,good=starts.Length-1;
            input=await Count(good);
            while(good-bad>1&&Room(input)>=reserve){
                int mid=(bad+good)/2;
                var candidate=await Count(mid);
                if(Room(candidate)>=reserve){good=mid;input=candidate;}else bad=mid;
            }
            at=good;
        }
        var room=Room(input);
        if(room<=0)throw new InvalidOperationException(T("当前输入和工具内容超出本轮可用空间，请调大对话上下文或缩短消息和附件。","The input and tool results exceed the available space. Increase the context or shorten messages and attachments."));
        var maximum=output==0&&!forceCap&&room>=32768?0:(int)Math.Min(output>0?output:int.MaxValue,room);
        return (make(starts[at],maximum),at,false,input);
    }
}
