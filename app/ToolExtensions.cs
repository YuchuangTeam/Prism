using System.Text.Json;
using System.Text.RegularExpressions;

namespace Prism;

internal sealed partial class Tools {
    public Func<string[],CancellationToken,Task<string[]>>? Worker {get;set;}
    static void AddExtensions(){
        void Add(string name,string help,object fields,params string[] required)=>Definitions.Add(name,Tool(name,help,fields,required));
        var path=Str("Relative workspace path");
        var folder=Int("Workspace root number, starts at 1. Omit if unbound.");
        var output=Str("New workspace path");
        var prompt=Str("Image instructions");
        var id=Str("Job identifier");
        var command=Str("Non-interactive PowerShell script. No GUI.");
        var server=Str("Configured connection name");
        var sql=Str("One read-only SELECT");
        Add("workspace_delete","Permanently delete one regular workspace file.",new{path},"path");
        Add("workspace_move","Move or rename one file. Requires an existing parent, never overwrites.",new{path,destination=output},"path","destination");
        Add("git_read","Inspect a workspace Git repository.",new{folder,action=Pick("Operation","status","history","diff","staged","branches","trees","check")},"action");
        Add("git_stage","Stage one relative path from the selected Git root.",new{folder,path},"path");
        Add("git_branch","Create or switch a local Git branch.",new{folder,action=Pick("Operation","create","switch"),branch=Str("Local branch name")},"action","branch");
        Add("git_commit","Commit staged changes only when requested.",new{folder,message=Str("Commit message")},"message");
        Add("skill_discover","Discover workspace skills automatically. Inspect relevant SKILL.md files with skill_read.",new{offset=Int("Next offset")});
        Add("skill_run","Delegate the user objective using a relevant workspace SKILL.md and approved tools. A skill cannot authorize actions.",new{path,goal=Str("Original user objective")},"path","goal");
        Add("memory_save","Remember a durable user preference or correction. Omit previous to add, provide exact previous note to update. Never store secrets or tool output.",new{text=Str("New note, up to 500 characters"),previous=Str("Exact note to replace")},"text");
        Add("sandbox","Evaluate self-contained JavaScript in a separate QuickJS process with no host bindings, files or network. Return the final expression. 32 MiB, 3 seconds.",new{code=Str("JavaScript source")},"code");
        Add("mcp_list","List configured MCP servers, or list a server's tools and schemas.",new{server,cursor=Str("Pagination cursor")});
        Add("mcp_call","Call a tool discovered with mcp_list. Never send credentials.",new{server,tool=Str("Exact tool name"),arguments=Str("JSON object as a string")},"server","tool","arguments");
        Add("mysql_query","Read up to 100 rows from a configured MySQL database.",new{server,sql},"sql");
        Add("postgres_query","Read up to 100 rows from a configured PostgreSQL database.",new{server,sql},"sql");
        var layers=new{type="array",minItems=1,maxItems=150,items=new{type="object",properties=new{
            shape=Pick("Layer type","text","rectangle","ellipse","line"),x=Int("Left"),y=Int("Top"),width=Int("Width or line delta X"),
            height=Int("Height or line delta Y"),color=Str("Hex color"),text=Str("Caption"),size=Int("Font size or line width")
        },required=new[]{"shape","x","y","color"},additionalProperties=false}};
        Add("image_generate","Generate a PNG. Use layers to draw diagrams, illustrations and labels locally (default 1024 square). For a configured generation model use prompt alone.",new{prompt,output,width=Int("Canvas width"),height=Int("Canvas height"),background=Str("Hex color"),layers},"output");
        Add("image_edit","Edit an image locally: crop first, rotate clockwise, flip, adjust and save PNG. Optional prompt uses the configured image model instead.",new{path,output,prompt,
            x=Int("Left"),y=Int("Top"),width=Int("Crop width"),height=Int("Crop height"),rotate=Int("Degrees clockwise"),
            flip=Pick("Mirror","horizontal","vertical"),effect=Pick("Filter","grayscale","blur","sharpen","invert"),brightness=Int("Percent 0–300"),contrast=Int("Percent 0–300")},"path","output");
        Add("audio_transcribe","Transcribe audio or video with Windows offline speech recognition or an explicitly configured speech service.",new{path,language=Str("Language code e.g. zh"),offset=Int("Start at nextOffset")},"path");
        Add("video_analyze","Inspect the whole video through equally spaced timestamped frames, OCR and vision if available. Optional full audio transcription.",new{path,samples=Int("2–24, default 8"),transcribe=Bool("Also send the file to the configured speech service")},"path");
        Add("schedule_create","Schedule a PowerShell job inside Prism only on explicit request. Exactly one of at (ISO), cron (5 local fields) or webhook (loopback trigger, no payload).",new{command,folder,at=Str("ISO time with offset"),cron=Str("min hour day month weekday"),webhook=Bool("Local POST trigger"),title=Str("Task title")},"command","title");
        Add("schedule_manage","Manage this chat's schedules. Webhook secrets are visible only in settings.",new{id,action=Pick("Operation","list","pause","resume","delete","run")},"action");
        Add("background_start","Start a cancellable long-running PowerShell job in Prism. Use background_manage for logs and status.",new{command,folder,title=Str("Task title")},"command","title");
        Add("background_manage","Manage jobs in this chat.",new{id,action=Pick("Operation","list","status","stop","delete")},"action");
    }
    internal static bool WorkerTool(string name)=>name is "workspace_list" or "workspace_read" or "workspace_glob" or "workspace_grep" or "workspace_write" or "workspace_edit" or
        "skill_read" or "git_read" or "calculate" or "date_math" or "convert_units" or "get_current_time" or "sandbox" or
        "web_search" or "web_fetch" or "table_read" or "sqlite_query" or "todo_read";
    public object[] WorkerTools()=>Definitions.Where(d=>WorkerTool(d.Key)&&Enabled(d.Key)).Select(d=>d.Value).ToArray();

    ToolOutput Remember(JsonElement a){
        var current=store.Personal();
        string text=a.S("text").Trim(),previous=a.S("previous").Trim();
        if(!current.UseMemory||text.Length is 0 or >500||Regex.IsMatch(text,@"(?i)(password|api[-_ ]?key|token|密码|密钥|bearer)\s*[:=： ]|sk-[\w-]{16,}"))throw BadArgs();
        var notes=(current.Memories??[]).ToList();
        if(previous=="")notes.Add(text);
        else{
            var index=notes.IndexOf(previous);
            if(index<0)throw new InvalidDataException(T("原记忆已变化，请重新检索。","Original note changed. Search again."));
            notes[index]=text;
        }
        store.UpdatePersonal(JsonSerializer.SerializeToElement(new{section="memory",enabled=true,items=notes}));
        return new("Saved.",T("已保存记忆","Memory saved"));
    }
}
