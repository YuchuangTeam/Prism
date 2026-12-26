using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace Prism;

internal record WorkspaceDetails(string Icon,string Color,string[] Folders);
internal record ChatInfo(string Id,string Title,long Updated,string ProjectId);
internal record SidebarItem(string? Name=null,bool Pinned=false,bool Archived=false,
    WorkspaceDetails? Details=null,long? Created=null,long? Updated=null);

internal sealed class Settings {
    public Dictionary<string,SidebarItem> Projects {get;set;} = new();
    public Dictionary<string,SidebarItem> Labels {get;set;} = new();
    public byte[]? ProtectedLabels {get;set;}
    public int Port {get;set;} = 42763;
    public bool Lan {get;set;}
    public bool BuiltInBrowser {get;set;} = true;
    public bool ComputerUse {get;set;}
    public BrowserOptions Browser {get;set;} = new();
    public Dictionary<string,string> Access {get;set;} = new();
    public string DefaultAccess {get;set;} = "full";
    // Preserve legacy disabled tools. Only consent cards can add grants in auto mode.
    public Dictionary<string,string> Rules {get;set;} = new();
    public Dictionary<string,Dictionary<string,string>> Overrides {get;set;} = new();
    public Dictionary<string,string> SiteRules {get;set;} = new();
    public Dictionary<string,string> Keys {get;set;} = new();
    // Null denotes a profile from before key management. An empty list is intentional.
    public List<ServiceKey>? ServiceKeys {get;set;}
    public List<RemoteModel> Remotes {get;set;} = new();
    public string Secret(string id) {
        if(!Keys.TryGetValue(id,out var data))return "";
        try {return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(data),
            Encoding.UTF8.GetBytes("Prism.Windows."+id),DataProtectionScope.CurrentUser));}
        catch(CryptographicException){throw new InvalidOperationException(T("当前用户无法读取保存的密钥，请到连接设置重新填写。","This user cannot read the saved key. Enter it again in connection settings."));}
    }
    public void SetSecret(string id,string key) {
        if((id is not ("service" or "exa" or "tavily")&&!Remotes.Any(m=>m.Id==id)&&ServiceKeys?.Any(k=>k.Id==id)!=true)||key.Length>4096||key.Any(c=>c<'!'||c>'~'))
            throw new ArgumentException(T("密钥格式无效。","Invalid key format."));
        if(key==""){Keys.Remove(id);return;}
        Keys[id]=Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key),
            Encoding.UTF8.GetBytes("Prism.Windows."+id),DataProtectionScope.CurrentUser));
    }
    public object View()=>new {Port,Lan,BuiltInBrowser,ComputerUse,Browser,Access,DefaultAccess,SiteRules,Projects,Labels,Remotes,ServiceKeys,keys=Keys.Keys.ToArray(),search=SearchService.Options};
    public string AccessFor(string id)=>Access.GetValueOrDefault(id,DefaultAccess);
    public void SetAccess(string id,string mode){
        if(mode is not ("full" or "auto" or "ask"))throw new ArgumentException(T("无效的权限模式。","Invalid permission mode."));
        if(id=="")DefaultAccess=mode;else Access[Store.CheckId(id)]=mode;
    }
    // Computer-use tools are off until the user enables them on the Computer use page.
    internal static bool IsComputerTool(string name)=>name.StartsWith("computer_",StringComparison.Ordinal);
    internal static bool IsComputerRead(string name,string? windowAction=null)=>name is "computer_tree" or "computer_wait"||name=="computer_window"&&windowAction=="list";
    public string Policy(string id,string name,string? host=null,bool readOnly=false){
        bool computer=IsComputerTool(name);
        if(!Tools.Known(name))return "deny";
        if(computer&&!ComputerUse)return "deny";
        var chat=Overrides.GetValueOrDefault(id);
        var site=(name is "web_fetch" or "http_request" or "computer_browser" or "geocode")&&host!=null?SiteRules.GetValueOrDefault(host):null;
        if(Rules.GetValueOrDefault(name)=="deny"||chat?.GetValueOrDefault(name)=="deny"||site=="deny")return "deny";
        return AccessFor(id) switch {
            "full"=>"allow",
            "auto" when computer=>readOnly||IsComputerRead(name)?"allow":chat?.GetValueOrDefault(GrantKey(name,host))=="allow"?"allow":"ask",
            "auto" when name=="web_fetch"=>site=="allow"||chat?.GetValueOrDefault("site:"+host)=="allow"?"allow":"ask",
            "auto" when WorkspaceFiles.IsTool(name)||Tools.Sensitive(name)=>chat?.GetValueOrDefault(GrantKey(name,host))=="allow"?"allow":"ask",
            "auto"=>"allow",
            _=>"ask"
        };
    }
    static string GrantKey(string name,string? host)=>name switch{
        "web_fetch" when host!=null=>"site:"+host,
        "http_request" or "computer_browser" or "mcp_call" or "mcp_list" or "mysql_query" or "postgres_query" or "image_edit" or "image_generate" or "audio_transcribe" or "video_analyze" when host!=null=>name+":"+host,
        _=>name
    };
    public void Grant(string id,string name,string? host){
        if(AccessFor(id)!="auto"||Policy(id,name,host)!="ask")throw new InvalidOperationException(T("请求已过期。","This request has expired."));
        var key=GrantKey(name,host);
        if(!Overrides.TryGetValue(id,out var chat))Overrides[id]=chat=new();
        chat[key]="allow";
    }
    internal void MigrateAccess(bool legacyWeb){
        // The workspace preview wrote 'ask' for both tools even without a user choice.
        if(Rules.Any(r=>r.Value=="ask"&&!WorkspaceFiles.IsTool(r.Key)&&r.Key!="web_search"&&!(legacyWeb&&r.Key=="web_fetch")))
            DefaultAccess="ask";
        Rules=Rules.Where(r=>r.Value=="deny"&&r.Key!="web_search").ToDictionary();
        foreach(var (id,chat) in Overrides.ToArray()){
            if(chat.ContainsValue("ask"))Access[id]="ask";
            var keep=chat.Where(r=>r.Value=="deny"&&r.Key!="web_search"||r.Value=="allow"&&WorkspaceFiles.IsTool(r.Key)).ToDictionary();
            if(keep.Count==0)Overrides.Remove(id);else Overrides[id]=keep;
        }
    }

}

internal sealed partial class Store {
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web){DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};
    public string Root {get;}
    readonly string settingsPath,folder;
    readonly Dictionary<string,string> chatProjects=new();
    public SearchService Search {get;}
    public Settings Config {get;private set;}
    public Store(string root) {
        Root=root;folder=Path.Combine(root,"Chats");Directory.CreateDirectory(folder);
        ExcludeFromIndex(folder);
        Search=new(Path.Combine(root,"search-cooldowns.json"));
        settingsPath=Path.Combine(root,"settings.json");
        Config=new();
        if(File.Exists(settingsPath)){
            using var doc=JsonDocument.Parse(File.ReadAllBytes(settingsPath));
            Config=doc.Deserialize<Settings>(Json)??throw new InvalidDataException(T("设置文件无效。","Invalid settings file."));
            if(Config.ProtectedLabels is {} saved){
                var clear=Unprotect(saved);
                try{Config.Labels=JsonSerializer.Deserialize<Dictionary<string,SidebarItem>>(clear,Json)??new();}
                finally{CryptographicOperations.ZeroMemory(clear);}
                Config.ProtectedLabels=null;
            }
            if(!doc.RootElement.TryGetProperty("defaultAccess",out _))
                Config.MigrateAccess(!doc.RootElement.TryGetProperty("access",out _));
        }
        RecoverDeletions();
    }
    // Freeze the old default for saved chats that never chose an explicit mode.
    // This avoids rewriting settings on every chat save, including imported conversations.
    public void SetDefaultAccess(string mode){
        Change(s=>{
            foreach(var file in Directory.EnumerateFiles(folder,"*.json"))
                if(Guid.TryParseExact(Path.GetFileNameWithoutExtension(file),"D",out var id))
                    s.Access.TryAdd(id.ToString("D"),s.DefaultAccess);
            s.SetAccess("",mode);
        });
    }
    public long ComputerRevision {get;private set;}
    public event Action? Changed;
    public void Change(Action<Settings> update) {
        var next=JsonSerializer.Deserialize<Settings>(JsonSerializer.SerializeToUtf8Bytes(Config,Json),Json)!;
        update(next);
        bool desktopChanged=Config.ComputerUse!=next.ComputerUse;
        if(desktopChanged&&!next.ComputerUse){
            foreach(var (chat,grants) in next.Overrides.ToArray()){
                foreach(var key in grants.Where(g=>Settings.IsComputerTool(g.Key)&&g.Value=="allow").Select(g=>g.Key).ToArray())
                    grants.Remove(key);
                if(grants.Count==0)next.Overrides.Remove(chat);
            }
        }
        var labels=next.Labels;
        if(labels.Count>0){
            next.ProtectedLabels=Protect(JsonSerializer.SerializeToUtf8Bytes(labels,Json));
            next.Labels=new();
        }
        Write(settingsPath,JsonSerializer.SerializeToUtf8Bytes(next,Json));
        next.Labels=labels;next.ProtectedLabels=null;Config=next;
        if(desktopChanged)ComputerRevision++;
        Changed?.Invoke();
    }
    public static string CheckId(string id)=>Guid.TryParseExact(id,"D",out var value)?value.ToString("D"):throw new InvalidDataException(T("无效的会话 ID。","Invalid chat ID."));
    string ChatFile(string id)=>Path.Combine(folder,CheckId(id)+".json");
    internal static void Write(string path,byte[] bytes){
        var temp=path+".tmp";
        File.Delete(temp);
        try{
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                stream.Write(bytes);
                stream.Flush(true);
            }
            ExcludeFromIndex(temp);
            File.Move(temp,path,true);
        }
        finally{File.Delete(temp);}
    }
    string? BoundProject(string file){
        if(chatProjects.TryGetValue(file,out var project))return project;
        if(!File.Exists(file))return null;
        var previous=ReadChat(file);
        return previous.Get("messages").Rows().Any()?chatProjects[file]=previous.S("projectId"):null;
    }
    public string[] WorkspaceFolders(string chatId){
        var project=BoundProject(ChatFile(chatId));
        return project is {Length:>0}&&Config.Projects.GetValueOrDefault(project) is {Archived:false,Details:{} details}
            ?details.Folders:[];
    }
    public void Save(JsonElement chat){
        var file=ChatFile(chat.S("id"));
        if(chat.GetProperty("messages").ValueKind!=JsonValueKind.Array)throw new InvalidDataException();
        // Bind once on the first turn and reuse the binding for tools and streamed saves.
        var project=BoundProject(file);
        if(project!=null&&project!=chat.S("projectId"))throw new InvalidOperationException(T("开始对话后无法更改工作区。","The workspace cannot be changed once a chat starts."));
        Write(file,JsonSerializer.SerializeToUtf8Bytes(new{protectedChat=Protect(JsonSerializer.SerializeToUtf8Bytes(chat,Json))},Json));
        if(chat.Get("messages").Rows().Any())chatProjects[file]=chat.S("projectId");
    }
    // Sidebar metadata is independent from streamed message snapshots.
    public void Organize(string kind,string id,string action,string name="",WorkspaceDetails? details=null){
        id=CheckId(id);
        if(kind is not ("chat" or "project"))throw new ArgumentException(T("未知的项目类型。","Unknown entry type."));
        if(kind=="chat"&&!File.Exists(ChatFile(id)))throw new InvalidOperationException(T("对话不存在。","Chat not found."));
        name=name.Trim();
        if(kind=="project"&&action=="create"){
            if(details?.Folders is not {Length:>0}||details.Folders.Any(p=>!Path.IsPathFullyQualified(p)||!Directory.Exists(p)))
                throw new ArgumentException(T("请先选择有效的源文件夹。","Select a valid source folder first."));
            if(name==""){
                var folder=new DirectoryInfo(details.Folders[0]).Name.TrimEnd('\\','/');
                name=folder[..Math.Min(100,folder.Length)];
            }
        }
        if(action is "create" or "rename" && (name.Length is 0 or >100||name.Any(char.IsControl)))
            throw new ArgumentException(T("名称须为 1 至 100 个字符。","Enter a name with 1–100 characters."));
        if(details!=null){
            if(kind!="project"||action is not ("create" or "rename")||
                details.Icon is not {Length: >0 and <=32}||details.Color is not {Length: >0 and <=32}||
                details.Folders==null||details.Folders.Any(path=>string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path)))
                throw new ArgumentException(T("工作区信息无效。","Invalid workspace details."));
            details=details with{Folders=details.Folders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()};
        }
        var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        Change(s=>{
            var items=kind=="project"?s.Projects:s.Labels;
            var found=items.TryGetValue(id,out var row);
            if(kind=="project"&&!found&&action!="create")throw new InvalidOperationException(T("工作区不存在。","Workspace not found."));
            row??=new();
            if(kind=="project"&&action=="rename"&&details!=null&&row.Details!=null&&
                !row.Details.Folders.SequenceEqual(details.Folders,StringComparer.Ordinal)){
                foreach(var (chatId,grants) in s.Overrides.ToArray()){
                    if(!grants.Any(r=>Tools.UsesFolder(r.Key)&&r.Value=="allow")||BoundProject(ChatFile(chatId))!=id)continue;
                    foreach(var key in grants.Keys.Where(Tools.UsesFolder).ToArray())
                        if(grants.GetValueOrDefault(key)=="allow")grants.Remove(key);
                    if(grants.Count==0)s.Overrides.Remove(chatId);
                }
            }
            items[id]=action switch{
                "create" when kind=="project"&&!found=>new(name,Details:details,Created:now,Updated:now),
                "rename" when kind=="project"=>row with{Name=name,Details=details??row.Details,Updated=now},
                "rename"=>row with{Name=name},
                "pin"=>row with{Pinned=!row.Pinned},
                "archive"=>row with{Archived=true},
                "restore"=>row with{Archived=false},
                _=>throw new ArgumentException(T("无效的菜单操作。","Invalid menu action."))
            };
        });
    }
    public void Delete(string id)=>DeleteChats([CheckId(id)]);
    public void UpdateArchive(string projectId,string[] ids,bool whole,string action){
        if(projectId!="")projectId=CheckId(projectId);
        var project=Config.Projects.GetValueOrDefault(projectId);
        var hidden=project?.Archived==true;
        var selected=ids.Select(CheckId).ToHashSet();
        var group=List(strict:hidden&&whole).Where(c=>c.ProjectId==projectId&&(hidden||Config.Labels.GetValueOrDefault(c.Id)?.Archived==true))
            .Select(c=>c.Id).ToHashSet();
        // A stale confirmation may never affect a different or newly archived chat.
        if(selected.Count!=ids.Length||(!hidden&&group.Count==0)||
           (whole?!group.SetEquals(selected):selected.Count!=1||!selected.IsSubsetOf(group)))
            throw new InvalidOperationException(T("归档列表已更改，请重试。","The archive changed. Try again."));
        if(action=="delete"){
            DeleteChats(selected,hidden&&whole?projectId:null);
            return;
        }
        if(action!="restore")throw new ArgumentException();
        Change(s=>{
            if(hidden)s.Projects[projectId]=project! with{Archived=false};
            // When restoring one child, keep its siblings hidden independently.
            foreach(var id in group){
                var label=s.Labels.GetValueOrDefault(id)??new SidebarItem();
                var archived=!selected.Contains(id);
                if(label.Archived!=archived)s.Labels[id]=label with{Archived=archived};
            }
        });
    }
    public bool HasChat(string id)=>File.Exists(ChatFile(id));
    public JsonElement Read(string id)=>ReadChat(ChatFile(id));
    public JsonElement Branch(string sourceId,int index){
        sourceId=CheckId(sourceId);
        var source=Read(sourceId);
        var history=source.Get("messages");
        if(index<1||index>=history.GetArrayLength()||history[index].S("role")!="assistant"||
           history[index].Get("working").ValueKind==JsonValueKind.True||history[index].Get("stopped").ValueKind==JsonValueKind.True||
           history[index].S("error")!=""||string.IsNullOrWhiteSpace(history[index].S("text")))
            throw new InvalidOperationException(T("请选择已完成的回复。","Select a completed reply."));
        var id=Guid.NewGuid().ToString("D");
        var title=Config.Labels.GetValueOrDefault(sourceId)?.Name??source.S("title");
        var summary=source.Get("summary");
        // A later summary can include turns after the split. Never carry those forward.
        var chat=JsonSerializer.SerializeToElement(new{
            id,title=title.StartsWith("分支 · ")||title.StartsWith("Branch · ")?title:T("分支 · ","Branch · ")+title,updated=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            projectId=source.S("projectId") is {Length:>0} project?project:null,
            model=source.S("model"),effort=source.S("effort"),
            contextLimit=source.N("contextLimit")>0?(long?)source.N("contextLimit"):null,
            summary=summary.N("count")>0&&summary.N("count")<=index&&summary.N("messageIndex")<=index?(JsonElement?)summary:null,
            messages=history.EnumerateArray().Take(index+1)
        },Json);
        Save(chat);
        try{
            // Keep restrictions, but a permission granted only to the original chat expires here.
            var restrictions=Config.Overrides.GetValueOrDefault(sourceId)?.Where(p=>p.Value!="allow").ToArray();
            var mode=Config.Access.GetValueOrDefault(sourceId);
            if(mode!=null||restrictions?.Length>0)Change(s=>{
                if(mode!=null)s.SetAccess(id,mode);
                if(restrictions?.Length>0)s.Overrides[id]=restrictions.ToDictionary();
            });
        }catch{
            File.Delete(ChatFile(id));chatProjects.Remove(ChatFile(id));
            throw;
        }
        return chat;
    }
    public List<ChatInfo> List(bool strict=false){
        var list=new List<ChatInfo>();
        foreach(var file in new DirectoryInfo(folder).GetFiles("*.json").OrderByDescending(f=>f.LastWriteTimeUtc)){
            try{
                var item=ReadChat(file.FullName);
                if(item.S("id")!=Path.GetFileNameWithoutExtension(file.Name)){
                    if(strict)throw new InvalidDataException(T("对话文件无效，无法核对工作区。","Cannot verify workspace membership because a chat file is invalid."));
                    continue;
                }
                list.Add(new(item.S("id"),item.S("title"),item.N("updated"),item.S("projectId")));
            }catch(Exception ex)when(!strict&&ex is (JsonException or IOException or CryptographicException or FormatException)){}
        }
        return list;
    }
}

internal static class Fields {
    public static JsonElement Get(this JsonElement node,string key)=>node.ValueKind==JsonValueKind.Object&&node.TryGetProperty(key,out var val)?val:default;
    public static string S(this JsonElement node,string key)=>node.Get(key).ValueKind==JsonValueKind.String?node.Get(key).GetString()!:"";
    public static long N(this JsonElement node,string key)=>node.Get(key) is {ValueKind:JsonValueKind.Number} v&&v.TryGetInt64(out var n)?n:0;
    public static IEnumerable<JsonElement> Rows(this JsonElement node)=>node.ValueKind==JsonValueKind.Array?node.EnumerateArray():[];
}
