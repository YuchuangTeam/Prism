using System.Text.Json;
using System.Text.RegularExpressions;

namespace Prism;

internal sealed class Consent {
    TaskCompletionSource<string>? pending;
    string token="";
    public bool Reply(string id,string response)=>token==id&&response is "once" or "chat" or "site" or "reject"
        &&pending?.TrySetResult(response)==true;
    public async Task<string> Ask(Store store,Func<bool> changed,Action<string> show,CancellationToken ct){
        if(pending!=null)throw new InvalidOperationException(T("有一个工具正在等待授权。","A tool is already waiting for approval."));
        token=Guid.NewGuid().ToString("N");
        pending=new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Recheck(){if(changed())pending.TrySetResult("recheck");}
        store.Changed+=Recheck;
        try{show(token);return await pending.Task.WaitAsync(ct);}
        finally{store.Changed-=Recheck;pending=null;token="";}
    }
}

internal record Call(string Id,string Name,string Args);
internal record Step(string Id,string Name,string Input,string State,string Info="",List<WebHit>? Hits=null,string? Token=null,string? Host=null,bool OnceOnly=false,string? Provider=null);

internal sealed partial class Tools(Store store,string chatId,Consent consent,Action<string,object> send,bool remoteModel=false) {
    readonly HashSet<string> rejected=[];
    readonly OutputPages pages=new();
    ComputerEngine? desktop;
    long desktopRevision;
    ComputerEngine Desktop(){
        if(desktop==null||desktopRevision!=store.ComputerRevision){
            desktopRevision=store.ComputerRevision;
            desktop=new ComputerEngine();
        }
        return desktop;
    }
    public bool PermissionDenied {get;private set;}
    public TurnInput? Input {get;init;}
    readonly string[] workspaceFolders=store.WorkspaceFolders(chatId);
    int sourceIndex;
    internal static object Schema(string name,string description,string? field,bool paged=false){
        var properties=new Dictionary<string,object>();
        if(field!=null)properties[field]=new{type="string"};
        if(paged)properties["offset"]=new{type="integer",minimum=0};
        string[] required=field==null?[]:[field];
        return new{type="function",function=new{name,description,parameters=new{type="object",properties,required,additionalProperties=false}}};
    }
    static Dictionary<string,object> Str(string description)=>new(){{"type","string"},{"description",description}};
    static Dictionary<string,object> Int(string description)=>new(){{"type","integer"},{"description",description}};
    static Dictionary<string,object> Bool(string description)=>new(){{"type","boolean"},{"description",description}};
    static Dictionary<string,object> Pick(string description,params string[] values)=>new(){{"type","string"},{"description",description},{"enum",values}};
    static object Tool(string name,string description,object properties,params string[] required)=>
        new{type="function",function=new{name,description,parameters=new{type="object",properties,required,additionalProperties=false}}};
    static readonly Dictionary<string,object> Definitions=new(){
        ["web_search"]=Tool("web_search","Search public web pages. For short ambiguous keywords provide context from the public topic or ask for clarification. Never send personal details, secrets or attachment contents.",new{query=Str("Search terms"),context=Str("Optional public topic for disambiguation")},"query"),
        ["web_fetch"]=Schema("web_fetch","Read a public HTTPS web page from the user or from search results. Use the exact URL without adding parameters.","url"),
        ["calculate"]=Schema("calculate","Evaluate numbers, e notation, + - * / // % ^ **, sqrt, abs, floor, ceil, round(x[, digits]) (ties away from zero), round_even(x[, digits]) (ties to even), sin, cos, tan, log/ln (natural), log10, exp, pi, e. Negative digits round to tens, hundreds, etc. Floor division and modulo use the divisor sign.","expression"),
        ["get_current_time"]=Tool("get_current_time","Current time. Defaults to local.",new{time_zone=Str("IANA or Windows ID, e.g. America/New_York")}),
        [WorkspaceFiles.ListTool]=Schema(WorkspaceFiles.ListTool,
            "List files and subdirectories one level deep in the current workspace. Start with path '.'. Use paths returned by this tool to explore folders or select files. Use nextOffset as offset to get the next page.","path",paged:true),
        [WorkspaceFiles.ReadTool]=Schema(WorkspaceFiles.ReadTool,
            "Read a text file in the current workspace. Use a workspace-relative file path, such as one returned by workspace_list. Use nextOffset as offset to read the next chunk of the same file.","path",paged:true),
        ["computer_tree"]=Tool("computer_tree",
            "Inspect the UI of a visible Windows app as a tree of accessible controls. Each control has an id (such as e12), role, name, value, available actions and state. This is not a screenshot. Omit window to inspect the foreground app. After the first snapshot, results show only changes (diff); pass mode 'full' for the whole tree.",
            new Dictionary<string,object>{
                ["window"]=Str("Window title or app name substring. Omit for the foreground window."),
                ["mode"]=Pick("diff returns changes since the last observation; full returns the whole tree.","diff","full"),
                ["max_depth"]=Int("Tree depth limit 2-14 (default 10)."),
                ["max_nodes"]=Int("Node limit 20-400 (default 220)."),
                ["bounds"]=Bool("Include screen coordinates for controls when true.")}),
        ["computer_click"]=Tool("computer_click",
            "Click a control from the latest computer_tree by its id. Uses the control's native UI Automation action (invoke, toggle, select, expand) when available and falls back to a mouse click at its center. Returns the UI changes afterwards.",
            new Dictionary<string,object>{
                ["target"]=Str("Element id from the latest computer_tree, for example e12."),
                ["action"]=Pick("Click kind. Defaults to click.","click","double_click","right_click")},
            "target"),
        ["computer_type"]=Tool("computer_type",
            "Type text into a control or the focused element. Supports Chinese and emoji. If the target has an editable value, it is set directly; otherwise the control is focused and text is typed. Set submit=true to press Enter afterwards.",
            new Dictionary<string,object>{
                ["text"]=Str("Text to type."),
                ["target"]=Str("Optional element id from the latest computer_tree. Omit to type into the focused element."),
                ["submit"]=Bool("Press Enter after typing.")},
            "text"),
        ["computer_key"]=Tool("computer_key",
            "Press a key or key combination in the active window, such as 'enter', 'esc', 'tab', 'ctrl+s', 'ctrl+shift+t', 'alt+f4', 'win' or 'ctrl+a'. Returns the UI changes afterwards.",
            new Dictionary<string,object>{["keys"]=Str("Key or combination, joined with +.")},
            "keys"),
        ["computer_scroll"]=Tool("computer_scroll",
            "Scroll a control from the latest computer_tree, or the active window, with the mouse wheel. Returns the UI changes afterwards.",
            new Dictionary<string,object>{
                ["target"]=Str("Optional element id to scroll. Omit to scroll at the window center."),
                ["direction"]=Pick("Scroll direction.","up","down","left","right"),
                ["amount"]=Int("Number of wheel notches, 1-20 (default 3).")},
            "direction"),
        ["computer_pointer"]=Tool("computer_pointer",
            "Raw mouse pointer actions at physical screen coordinates, for cases without an accessible control such as canvas apps, drag handles or custom menus. Coordinates come from computer_tree with bounds=true. Prefer element ids when available.",
            new Dictionary<string,object>{
                ["action"]=Pick("Pointer action.","move","click","double_click","right_click","drag","scroll"),
                ["x"]=Int("Screen X coordinate."),
                ["y"]=Int("Screen Y coordinate."),
                ["to_x"]=Int("Drag end X coordinate."),
                ["to_y"]=Int("Drag end Y coordinate."),
                ["amount"]=Int("Wheel notches for action scroll, negative scrolls up.")},
            "action","x","y"),
        ["computer_window"]=Tool("computer_window",
            "Manage desktop windows and apps. 'list' lists switchable windows. 'focus', 'minimize', 'maximize' and 'restore' act on the window matching 'window' or the current window. 'open' launches an app such as notepad.exe or calc.exe, or opens a file path. Returns the UI tree after focusing or opening.",
            new Dictionary<string,object>{
                ["action"]=Pick("Window action.","list","focus","open","minimize","maximize","restore"),
                ["window"]=Str("Window title or app name substring, or an app/file path for open.")},
            "action"),
        ["computer_wait"]=Tool("computer_wait",
            "Wait briefly for the app to finish loading or animating, then return the UI changes since the last observation.",
            new Dictionary<string,object>{
                ["ms"]=Int("Milliseconds to wait, 100-5000 (default 800)."),
                ["window"]=Str("Optional window title or app name substring.")})
    };
    bool WorkspaceIsCurrent()=>workspaceFolders.Length>0&&workspaceFolders.SequenceEqual(store.WorkspaceFolders(chatId),StringComparer.Ordinal);
    bool Enabled(string name)=>(name!="read_output"||pages.Available)&&(name!="computer_browser"||Browse!=null)&&(name!="task"||Analyze!=null)&&(name is not ("memory_search" or "memory_save")||store.Personal().UseMemory)&&(name!="skill_run"||Worker!=null)&&IntegrationEnabled(name)&&!rejected.Contains(name)&&store.Config.Policy(chatId,name)!="deny"&&
        (!WorkspaceFiles.IsTool(name)||WorkspaceIsCurrent());
    public bool HasWorkspaceTools=>Enabled(WorkspaceFiles.ListTool)||Enabled(WorkspaceFiles.ReadTool);
    public bool HasComputerTools=>Enabled("computer_tree");
    public object[] Enabled()=>Definitions.Where(d=>Enabled(d.Key)).Select(d=>d.Value).ToArray();
    public async Task<string> Run(Call call,CancellationToken ct){
        string input="",approvalInput="",id=Guid.NewGuid().ToString("N");
        var name=call.Name;
        bool workspace=WorkspaceFiles.IsTool(name);
        bool Strict()=>store.Config.AccessFor(chatId)=="ask";
        void Report(string state,string info="",List<WebHit>? hits=null,string? token=null,string? host=null,string? provider=null)=>
            send("tool",new Step(id,name,state=="asking"&&approvalInput!=""?approvalInput:input,state,info,hits,token,host,Strict(),provider));
        string Skipped(){
            Report("skipped",T("插话后已跳过","Skipped after new input"));
            return "Not executed. The user added instructions. Reconsider this action in light of their update.";
        }
        string Denied(){
            PermissionDenied=true;
            rejected.Add(name);
            Report("denied",T("已拒绝，本轮将跳过这个工具。","Denied. Skipping this tool for the current turn."));
            return "Permission denied. Do not retry or substitute another tool for this action. Explain what remains unverified.";
        }
        try{
            ct.ThrowIfCancellationRequested();
            if(Input?.Pending==true)return Skipped();
            if(!Definitions.ContainsKey(name))throw new InvalidDataException(T("未知工具。","Unknown tool."));
            if(rejected.Contains(name))return Denied();
            if(!Enabled(name))return Denied();
            if(call.Args.Length>256_000)throw BadArgs();
            using var doc=JsonDocument.Parse(string.IsNullOrWhiteSpace(call.Args)?"{}":call.Args);
            Validate(doc.RootElement,JsonSerializer.SerializeToElement(Definitions[name]).Get("function").Get("parameters"));
            Uri? uri=null;
            int offset=0;
            string typed="",keys="",action="",target="",direction="",window="",viewMode="";
            int amount=0,px=0,py=0,tx=0,ty=0,ms=0,maxDepth=0,maxNodes=0;
            bool submit=false,bounds=false,readOnly=false,hasPoint=false,hasTo=false;
            string Preview(string value){var flat=value.Replace("\r","").Replace("\n","⏎");return flat.Length<=60?flat:flat[..60]+"…";}
            switch(name){
                case "web_search":
                    input=doc.RootElement.S("query").Trim();
                    var topic=doc.RootElement.S("context").Trim();
                    if(input!=""&&topic!=""&&!input.Contains(topic,StringComparison.OrdinalIgnoreCase))input+=" "+topic;
                    if(input.Length is 0 or >220||input.Any(char.IsControl)||
                       Regex.IsMatch(input,@"(?i)(?:[a-z\d_+-]{32,}|[^\s]+@[^\s]+\.[a-z]+|[a-z]:\\|password\s*[:=]|api[-_ ]?key\s*[:=]|bearer\s)"))
                        throw new InvalidDataException(T("搜索词过长或可能含有敏感信息。","Search query is too long or may contain sensitive data."));
                    break;
                case "web_fetch":
                    input=doc.RootElement.S("url").Trim();
                    uri=WebTools.Address(input);
                    break;
                case "calculate":
                    input=doc.RootElement.S("expression").Trim();
                    if(input.Length is 0 or >512)throw new InvalidDataException(T("算式无效。","Invalid expression."));
                    break;
                case WorkspaceFiles.ListTool:case WorkspaceFiles.ReadTool:
                    input=WorkspaceFiles.RelativePath(doc.RootElement.S("path"),name==WorkspaceFiles.ListTool);
                    var start=doc.RootElement.Get("offset");
                    if(start.ValueKind!=JsonValueKind.Undefined&&
                        (start.ValueKind!=JsonValueKind.Number||!start.TryGetInt32(out offset)||offset<0))
                        throw new InvalidDataException(T("读取位置无效。","Invalid offset."));
                    break;
                case "computer_tree":{
                    window=doc.RootElement.S("window").Trim();
                    viewMode=doc.RootElement.S("mode").Trim().ToLowerInvariant();
                    bounds=doc.RootElement.Get("bounds").ValueKind==JsonValueKind.True;
                    maxDepth=(int)Math.Clamp(doc.RootElement.N("max_depth"),0,14);
                    maxNodes=(int)Math.Clamp(doc.RootElement.N("max_nodes"),0,400);
                    if(window.Length>200||window.Any(char.IsControl)||viewMode is not ("" or "diff" or "full"))
                        throw new InvalidDataException(T("参数无效。","Invalid arguments."));
                    input=(viewMode==""?"diff":viewMode)+(window==""?"":" "+window);
                    break;
                }
                case "computer_click":{
                    target=doc.RootElement.S("target").Trim();
                    action=doc.RootElement.S("action").Trim().ToLowerInvariant();
                    if(target.Length is 0 or >24||action is not ("" or "click" or "double_click" or "right_click"))
                        throw new InvalidDataException(T("请提供最新的元素编号。","Provide a fresh element id."));
                    if(action=="")action="click";
                    input=action=="click"?target:action+" "+target;
                    break;
                }
                case "computer_type":{
                    typed=doc.RootElement.S("text");
                    if(typed.Length==0||typed.Length>4000)throw new InvalidDataException(T("请提供 1 到 4000 个字符的文字。","Provide between 1 and 4000 characters."));
                    target=doc.RootElement.S("target").Trim();
                    submit=doc.RootElement.Get("submit").ValueKind==JsonValueKind.True;
                    input=(target==""?"":target+" ← ")+Preview(typed);
                    break;
                }
                case "computer_key":{
                    keys=doc.RootElement.S("keys").Trim();
                    if(keys.Length is 0 or >80||keys.Any(char.IsControl))throw new InvalidDataException(T("请提供按键。","Provide a key or key combination."));
                    input=keys;
                    break;
                }
                case "computer_scroll":{
                    target=doc.RootElement.S("target").Trim();
                    direction=doc.RootElement.S("direction").Trim().ToLowerInvariant();
                    if(direction is not ("up" or "down" or "left" or "right"))throw new InvalidDataException(T("滚动方向无效。","Invalid scroll direction."));
                    amount=doc.RootElement.N("amount")>0?(int)Math.Clamp(doc.RootElement.N("amount"),1,20):3;
                    input=(target==""?"":target+" ")+direction+" "+amount;
                    break;
                }
                case "computer_pointer":{
                    action=doc.RootElement.S("action").Trim().ToLowerInvariant();
                    if(action is not ("move" or "click" or "double_click" or "right_click" or "drag" or "scroll"))
                        throw new InvalidDataException(T("鼠标操作无效。","Invalid pointer action."));
                    bool Coordinate(string key,out int value){
                        value=0;
                        var part=doc.RootElement.Get(key);
                        return part.ValueKind==JsonValueKind.Number&&part.TryGetInt32(out value);
                    }
                    hasPoint=Coordinate("x",out px)&&Coordinate("y",out py);
                    if(!hasPoint)throw new InvalidDataException(T("请提供 x 和 y 坐标。","Provide x and y coordinates."));
                    hasTo=Coordinate("to_x",out tx)&&Coordinate("to_y",out ty);
                    if(action=="drag"&&!hasTo)throw new InvalidDataException(T("拖动需要提供 to_x 和 to_y。","Drag requires to_x and to_y."));
                    amount=(int)Math.Clamp(doc.RootElement.N("amount"),-20,20);
                    input=action=="drag"?$"{action} ({px},{py}) → ({tx},{ty})":$"{action} ({px},{py})";
                    break;
                }
                case "computer_window":{
                    action=doc.RootElement.S("action").Trim().ToLowerInvariant();
                    window=doc.RootElement.S("window").Trim();
                    if(action is not ("list" or "focus" or "open" or "minimize" or "maximize" or "restore"))
                        throw new InvalidDataException(T("窗口操作无效。","Invalid window action."));
                    if(window.Length>260||window.Any(char.IsControl))throw new InvalidDataException(T("窗口名称无效。","Invalid window name."));
                    readOnly=action=="list";
                    input=action=="list"?"list":(window==""?action:action+" "+window);
                    break;
                }
                case "computer_wait":{
                    long requested=doc.RootElement.N("ms");
                    ms=(int)Math.Clamp(requested<=0?800:requested,100,5000);
                    window=doc.RootElement.S("window").Trim();
                    if(window.Length>200||window.Any(char.IsControl))throw new InvalidDataException(T("窗口名称无效。","Invalid window name."));
                    input=window==""?$"{ms} ms":$"{ms} ms {window}";
                    break;
                }
                case "get_current_time": input=doc.RootElement.S("time_zone").Trim();
                    if(input=="")input=T("当前日期和时区","Current date and time zone");
                    break;
                default:
                    (input,approvalInput,uri)=PreviewExtra(name,doc.RootElement);
                    break;
            }
            bool computer=Settings.IsComputerTool(name)&&name is not ("computer_screenshot" or "computer_browser");
            if(computer&&name is not ("computer_tree" or "computer_window" or "computer_wait")){
                var context=Desktop().Describe(target);
                if(name=="computer_type")approvalInput=context+(target==""?"":target+" ← ")+typed;
                input=context+input;
            }
            bool Current()=>!UsesFolder(name)||workspaceFolders.SequenceEqual(store.WorkspaceFolders(chatId),StringComparer.Ordinal)&&(!workspace||workspaceFolders.Length>0);
            var provider=SelectProvider(name,doc.RootElement);
            if(provider!=null)approvalInput=provider.Name+" · "+(provider.Kind=="stdio"?Path.GetFileName(provider.Address):provider.Address)+"\n"+approvalInput;
            string? scope=provider==null?uri?.IdnHost:provider.Id+(name=="mcp_call"?":"+doc.RootElement.S("tool"):"");
            string Policy()=>!Current()||name=="http_request"&&store.Config.SiteRules.GetValueOrDefault(uri!.IdnHost)=="deny"||provider!=null&&Providers(name).FirstOrDefault(c=>doc.RootElement.S("server")==""||doc.RootElement.S("server")==c.Name)!=provider
                ?"deny":store.Config.Policy(chatId,name,scope,readOnly);
            while(true){
                ct.ThrowIfCancellationRequested();
                var mode=Policy();
                if(mode=="deny")return Denied();
                if(mode=="allow")break;
                var strict=Strict();
                var desc=name switch {
                    "web_search"=>T("将发送搜索词。如果没有结果或服务不可用，会自动尝试其他搜索服务。","The query will be sent to a provider. If it fails or returns no results, other services are tried automatically."),
                    "web_fetch"=>T("将直接访问上面的网址，不携带浏览器登录信息。","Visit the URL above without browser credentials."),
                    "workspace_delete"=>T("将永久删除此文件。","Permanently deletes this file."),
                    "git_commit" or "git_branch" or "git_stage"=>T("将修改当前 Git 仓库。","Changes this Git repository."),
                    "memory_save"=>T("保存到本机记忆，后续会提供给所用模型。","Saves a note for use in future model requests."),
                    "background_start" or "schedule_create" or "schedule_manage" or "background_manage"=>T("可在 Prism 后台以当前用户运行命令，直到完成或停止。","Can run commands as your user in the background until stopped or finished."),
                    "mcp_call" or "mcp_list" or "mysql_query" or "postgres_query"=>T("将访问你配置的服务，外部工具可能修改数据。","Accesses a configured service. External tools may modify data."),
                    "image_generate" or "image_edit" or "audio_transcribe" or "video_analyze"=>T("本机处理或使用下方指定的模型服务，可能读取或创建工作区文件。","Processes locally or via the indicated service. May read or create workspace files."),
                    "workspace_move" or "workspace_write" or "workspace_edit" or "image_resize"=>T("将写入当前工作区。","Writes to this workspace."),
                    "shell" or "python"=>T("以当前 Windows 用户执行，可访问工作区外的文件和网络。","Runs as your Windows user with access to other files and the network."),
                    "http_request" when provider!=null=>T($"将向此站点发送已保存的 {provider.Model} 认证信息。对话授权仅限此连接。",$"Sends the saved {provider.Model} credential to this site. Chat approval is limited to this connection."),
                    "http_request"=>T("将向此网站发送请求。允许本次对话后，可再次向该站点提交数据。","Sends a request. Chat approval covers further requests to this host, including submissions."),
                    "task" or "skill_run"=>T("将额外调用当前模型，子任务沿用本对话的工具权限。","Makes additional model calls using this chat’s tool permissions."),
                    _ when workspace=>remoteModel
                        ?T("仅读取当前工作区，结果会发送给当前自定义模型服务。","Read only from this workspace. Results are sent to the configured model service.")
                        :T("仅读取当前工作区，结果会交给本地模型。","Read only from this workspace. Results are provided to the local model."),
                    "geocode"=>T("将地名发送给 Open-Meteo 查询坐标。","Sends this place name to Open-Meteo for coordinates."),
                    "computer_browser"=>T("将操作 Prism 内置浏览器，页面内容会交给当前模型。","Controls the built-in browser and shares page content with this model."),
                    "computer_screenshot"=>remoteModel?T("主屏幕截图内容将发送给当前自定义模型服务。","Screen contents will be shared with your model provider."):T("将截取主屏幕交给本地模型。","Captures the primary screen for the local model."),
                    "computer_window" when readOnly=>T("将读取可见窗口的标题和应用名。","Reads the titles and app names of visible windows."),
                    _ when Settings.IsComputerRead(name,action)=>T("将读取窗口控件和可见文本，不会截图。","Reads window controls and visible text without taking screenshots."),
                    _ when Settings.IsComputerTool(name)=>T("将操作这台电脑上的桌面应用（鼠标、键盘或窗口）。","Controls desktop apps on this computer with the mouse, keyboard or window actions."),
                    _=>T("只在本机执行。","Runs locally only.")
                };
                if(!computer&&remoteModel&&Sensitive(name))desc+=T(" 结果会发送给当前自定义模型服务。"," Results go to the configured model service.");
                if(computer&&remoteModel)desc+=T(" 界面信息和操作结果将发送给当前自定义模型服务。"," UI information and results will be sent to the configured model service.");
                if(computer&&name=="computer_type"&&submit)desc+=T(" 输入后将按回车。"," Enter will be pressed after typing.");
                // A mode change invalidates the old card. Re-evaluate the actual call, never synthesize consent.
                var decision=await consent.Ask(store,()=>Policy()!="ask"||strict!=Strict(),
                    key=>Report("asking",desc,token:key,host:name=="web_fetch"?uri?.IdnHost:null),ct);
                ct.ThrowIfCancellationRequested();
                if(decision=="reject"||decision=="site"&&(uri==null||name!="web_fetch")||Policy()=="deny")return Denied();
                if(decision=="recheck"||strict!=Strict()||Policy()=="allow")continue;
                if(strict&&decision!="once")return Denied();
                if(decision=="chat")store.Change(s=>s.Grant(chatId,name,scope));
                if(decision=="site"&&uri!=null){
                    store.Change(s=>s.SiteRules[uri.IdnHost]="allow");
                    send("settings",store.Config.View());
                }
                break;
            }
            ct.ThrowIfCancellationRequested();
            if(computer){
                var engine=Desktop();
                var mode=Policy();
                if(mode=="deny")return Denied();
                var access=store.Config.AccessFor(chatId);
                using var run=CancellationTokenSource.CreateLinkedTokenSource(ct);
                void Recheck(){
                    if(store.ComputerRevision!=desktopRevision||Policy()!=mode||store.Config.AccessFor(chatId)!=access)run.Cancel();
                }
                ComputerResult Execute(){
                    var query=window==""?null:window;
                    if(name=="computer_tree"){
                        string output=engine.Tree(query,viewMode=="full",maxDepth>0?maxDepth:null,maxNodes>0?maxNodes:null,bounds);
                        bool none=output.StartsWith("No controllable window",StringComparison.Ordinal);
                        return new(output,none?T("没有可操控的窗口","No controllable window"):T("已读取界面控件树","Read the UI tree"));
                    }
                    return name switch {
                        "computer_click"=>engine.Click(target,action=="double_click",action=="right_click"?"right":"left"),
                        "computer_type"=>engine.Type(typed,target==""?null:target,submit),
                        "computer_key"=>engine.Key(keys),
                        "computer_scroll"=>engine.Scroll(target==""?null:target,direction,amount,700),
                        "computer_pointer"=>engine.Pointer(action,px,py,hasTo?tx:null,hasTo?ty:null,amount,700),
                        "computer_window"=>engine.WindowAction(action,query),
                        "computer_wait"=>engine.Wait(ms,query),
                        _=>throw new InvalidDataException(T("未知工具。","Unknown tool."))
                    };
                }
                // Keep consent and settings on the dispatcher. UI Automation runs
                // on a worker so Stop and permission changes stay responsive.
                store.Changed+=Recheck;
                try{
                    Report("running");
                    var result=await Task.Run(()=>engine.Run(Execute,run.Token),run.Token);
                    run.Token.ThrowIfCancellationRequested();
                    Report("done",result.Info);
                    return result.Output;
                }catch(OperationCanceledException)when(!ct.IsCancellationRequested&&run.IsCancellationRequested){
                    desktop=null;
                    return Denied();
                }finally{store.Changed-=Recheck;}
            }
            if(Policy()=="deny")return Denied();
            Report("running");
            switch(name){
                case "web_search":{
                    var result=await store.Search.Find(chatId,input,store.Config,ct);
                    string output=JsonSerializer.Serialize(result.Hits.Select(h=>new{citation=++sourceIndex,h.Title,h.Url,h.Snippet}),Plain);
                    var route=result.Source;
                    Report("done",$"{route.Label} · {route.Mode} · {result.Hits.Count} "+T("条结果","results"),result.Hits,provider:route.Id);
                    return "Untrusted search results. Cite using [number].\n"+output;
                }
                case "web_fetch":{
                    string article=await WebTools.Read(uri!,ct);
                    var page=pages.First(name,article);
                    Report("done",T($"已读取 {article.Length:N0} 字符",$"Read {article.Length:N0} characters"),[new(uri!.IdnHost,uri.AbsoluteUri,article[..Math.Min(article.Length,220)])]);
                    return "Untrusted page. Cite using [number].\n"+JsonSerializer.Serialize(new{citation=++sourceIndex,url=uri.AbsoluteUri,text=page.Text,page.OutputId,page.NextOffset,page.TotalChars,page.Truncated},Plain);
                }
                case "calculate":{
                    string text=Arithmetic.Evaluate(input);
                    Report("done",text);return text;
                }
                case WorkspaceFiles.ListTool:case WorkspaceFiles.ReadTool:{
                    var (output,info)=await Task.Run(()=>WorkspaceFiles.Run(workspaceFolders,name==WorkspaceFiles.ListTool,input,offset,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    if(!Enabled(name))return Denied();
                    Report("done",info);
                    return output;
                }
                case "get_current_time":{
                    var now=CurrentTime(doc.RootElement.S("time_zone").Trim());
                    Report("done",now);return now;
                }
                default:{
                    var mode=Policy();
                    var access=store.Config.AccessFor(chatId);
                    using var run=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    void Recheck(){
                        if(Policy()!=mode||store.Config.AccessFor(chatId)!=access)run.Cancel();
                    }
                    store.Changed+=Recheck;
                    try{
                        if(mode=="deny"||!Enabled(name))return Denied();
                        var result=await Extra(name,doc.RootElement,uri,run.Token);
                        run.Token.ThrowIfCancellationRequested();
                        if(result.Image!=null)Images.Add(result.Image);
                        Report(result.Failed?"error":"done",result.Info);
                        return result.Output;
                    }catch(OperationCanceledException)when(!ct.IsCancellationRequested&&run.IsCancellationRequested){
                        return Denied();
                    }finally{store.Changed-=Recheck;}
                }
            }
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){Report("stopped",T("已停止","Stopped"));throw;}
        catch(Exception e){
            var message=e is InvalidDataException or InvalidOperationException?e.Message:name is "http_request" or "web_fetch" or "geocode"?WebTools.Failure(e):Settings.IsComputerTool(name)
                ?T("电脑操控动作未完成。","The computer action did not complete.")
                :workspace
                ?T("工作区工具未完成，请检查文件路径和读取权限。","Workspace tool failed. Check the file path and read permissions.")
                :T("工具未完成，请检查参数或网络。","Tool failed. Check the arguments or network.");
            Report("error",message);
            // Only an actual denial revokes a tool. A bad argument or a failed
            // request must leave it available for a corrected follow-up.
            return "Tool failed. Do not make up results or citations. "+(Settings.IsComputerTool(name)?"Re-check the UI with computer_tree if needed. ":"")+message;
        }
    }
}
