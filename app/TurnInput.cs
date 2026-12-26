using System.Text.Json;

namespace Prism;

// WebView requests and the agent loop share the dispatcher. A clarification
// belongs to exactly one live turn and never cancels an inference or a tool.
internal sealed class TurnInput(string chatId,string turnId) {
    readonly Queue<JsonElement> pending=new();
    readonly HashSet<string> seen=[];
    bool closed;
    public bool Pending=>pending.Count>0;
    public bool Add(JsonElement item){
        string id=item.S("id");
        if(closed||turnId==""||item.S("turnId")!=turnId||item.S("chatId")!=chatId||
            string.IsNullOrEmpty(id)||string.IsNullOrWhiteSpace(item.S("text"))||!seen.Add(id))return false;
        pending.Enqueue(JsonSerializer.SerializeToElement(new{
            id,role="user",text=item.S("text"),files=item.Get("files").Rows().ToArray()
        }));
        return true;
    }
    public JsonElement[] Drain(){
        var items=pending.ToArray();
        pending.Clear();
        return items;
    }
    public void Close()=>closed=true;
}
