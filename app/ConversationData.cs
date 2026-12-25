using System.Security.Cryptography;
using System.Text.Json;

namespace Prism;

internal sealed partial class Store {
    // Never put a plaintext chat or a renamed chat title in a new snapshot, even while replacing a file.
    static byte[] Protect(byte[] clear){
        try{return ProtectedData.Protect(clear,null,DataProtectionScope.CurrentUser);}
        finally{CryptographicOperations.ZeroMemory(clear);}
    }
    static byte[] Unprotect(byte[] bytes)=>ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
    static void ExcludeFromIndex(string path){
        var flags=File.GetAttributes(path);
        if(!flags.HasFlag(FileAttributes.NotContentIndexed))
            File.SetAttributes(path,flags|FileAttributes.NotContentIndexed);
    }
    static JsonElement ReadChat(string path){
        using var doc=JsonDocument.Parse(File.ReadAllBytes(path));
        var item=doc.RootElement;
        if(item.Get("protectedChat").ValueKind!=JsonValueKind.String)return item.Clone();
        var clear=Unprotect(item.Get("protectedChat").GetBytesFromBase64());
        try{return JsonSerializer.Deserialize<JsonElement>(clear);}
        finally{CryptographicOperations.ZeroMemory(clear);}
    }

    // Only the current backend process can hold these instance IDs. Never write the mapping to disk.
    readonly Dictionary<string,HashSet<string>> engineChats=new();
    internal void TrackInstance(string id,string instance){
        if(!engineChats.TryGetValue(instance,out var ids))engineChats.Add(instance,ids=new());
        ids.Add(CheckId(id));
    }
    internal async Task ReleaseCaches(string[] ids,Func<string,Task> release){
        foreach(var (instance,chats) in engineChats.ToArray()){
            if(!chats.Overlaps(ids))continue;
            await release(instance);
            engineChats.Remove(instance);
        }
    }

    // A journal holds only validated IDs. An interrupted deletion is completed before listing chats.
    sealed record Removal(string[] Ids,string? Project);
    string Journal=>Path.Combine(Root,"delete-pending.json");
    void RecoverDeletions(){
        if(File.Exists(Journal)){
            var pending=JsonSerializer.Deserialize<Removal>(File.ReadAllBytes(Journal),Json)??throw new InvalidDataException();
            FinishDeletion(pending);
        }
        foreach(var file in Directory.EnumerateFiles(folder,"*.json.tmp")){
            if(Guid.TryParseExact(Path.GetFileName(file)[..^9],"D",out _))File.Delete(file);
        }
        File.Delete(settingsPath+".tmp");
        File.Delete(Journal+".tmp");
    }
    void DeleteChats(IEnumerable<string> ids,string? removeProject=null){
        if(File.Exists(Journal))RecoverDeletions();
        var pending=new Removal(ids.Select(CheckId).Distinct().ToArray(),removeProject);
        Write(Journal,JsonSerializer.SerializeToUtf8Bytes(pending,Json));
        FinishDeletion(pending);
    }
    void FinishDeletion(Removal pending){
        var ids=pending.Ids.Select(CheckId).ToArray();
        var project=pending.Project==null?null:CheckId(pending.Project);
        // Derive paths only from the app's Chats directory and GUIDs, never from workspace folders or attachment names.
        foreach(var id in ids){
            var path=ChatFile(id);
            File.Delete(path+".tmp");
            File.Delete(path);
            chatProjects.Remove(path);
            Search.Forget(id);
        }
        Change(s=>{
            foreach(var id in ids){
                s.Overrides.Remove(id);
                s.Access.Remove(id);
                s.Labels.Remove(id);
            }
            if(project!=null)s.Projects.Remove(project);
        });
        File.Delete(Journal);
    }
}
