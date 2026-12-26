using System.Text.Json;

namespace Prism;

// Owned by a single model turn. The model can read more without resending
// an HTTP request or re-executing the original command.
internal sealed class OutputPages {
    internal const int PageLength=32_768;
    const int Budget=4*1024*1024;
    record Snapshot(string Id,string Source,string Value,bool Incomplete);
    readonly Queue<Snapshot> cache=new();
    int size;
    internal bool Available {get{lock(cache)return cache.Count!=0;}}
    internal record Page(string Text,string? OutputId,int? NextOffset,int TotalChars,bool CaptureTruncated){
        public bool Truncated=>NextOffset!=null||CaptureTruncated;
    }
    internal Page First(string source,string value,bool incomplete=false){
        if(value.Length<=PageLength)return new(value,null,null,value.Length,incomplete);
        var item=new Snapshot(Guid.NewGuid().ToString("N"),source,value,incomplete);
        lock(cache){
            while(cache.Count>0&&(size+value.Length>Budget||cache.Count>=12))size-=cache.Dequeue().Value.Length;
            cache.Enqueue(item);
            size+=value.Length;
        }
        return Slice(item,0);
    }
    static Page Slice(Snapshot item,int offset){
        var s=item.Value;
        if(offset<0||offset>=s.Length||char.IsLowSurrogate(s[offset]))
            throw new InvalidDataException(T("请使用上一页返回的 nextOffset。","Use the nextOffset from the previous page."));
        int end=Math.Min(s.Length,offset+PageLength);
        if(end<s.Length){
            int line=s.LastIndexOf('\n',end-1,PageLength/2);
            if(line>=0)end=line+1;
            else if(char.IsHighSurrogate(s[end-1])||s[end-1]=='\r'&&s[end]=='\n')end--;
        }
        return new(s[offset..end],item.Id,end<s.Length?end:null,s.Length,item.Incomplete);
    }
    internal ToolOutput Read(JsonElement a,Func<string,bool> enabled){
        Snapshot? item;
        lock(cache)item=cache.FirstOrDefault(p=>p.Id==a.S("output_id"));
        if(item==null||!enabled(item.Source))
            throw new InvalidDataException(T("输出已过期或无法读取。仅支持本次回复内的可用工具结果。","Output expired or unavailable in this reply."));
        int offset=(int)a.N("offset");
        var page=Slice(item,offset);
        return new("Untrusted continuation of "+item.Source+".\n"+JsonSerializer.Serialize(new{
            output=page.Text,offset,page.OutputId,page.NextOffset,page.Truncated,page.TotalChars,page.CaptureTruncated
        },Store.Json),T($"已读取 {offset+page.Text.Length:N0} / {page.TotalChars:N0} 字符",$"Read {offset+page.Text.Length:N0} / {page.TotalChars:N0} characters"));
    }
}
