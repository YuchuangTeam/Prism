using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Prism;

internal sealed class Cron {
    readonly HashSet<int>[] fields;
    readonly bool anyDay,anyWeek;
    internal Cron(string expression){
        var parts=expression.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(parts.Length!=5||expression.Length>160)throw Invalid();
        fields=[Parse(parts[0],0,59),Parse(parts[1],0,23),Parse(parts[2],1,31),Parse(parts[3],1,12),Parse(parts[4],0,7)];
        anyDay=parts[2]=="*";anyWeek=parts[4]=="*";
    }
    static InvalidDataException Invalid()=>new(T("请使用五段 Cron 表达式（分、时、日、月、星期）。","Use five cron fields (minute, hour, day, month, weekday)."));
    static HashSet<int> Parse(string token,int min,int max){
        HashSet<int> set=[];
        int Number(string text,int lower,int upper)=>text.All(char.IsAsciiDigit)&&int.TryParse(text,out int v)&&v>=lower&&v<=upper?v:throw Invalid();
        foreach(string term in token.Split(',')){
            var steps=term.Split('/');
            if(steps.Length>2)throw Invalid();
            int step=steps.Length==2?Number(steps[1],1,max+1):1;
            var span=steps[0].Split('-');
            if(span.Length>2)throw Invalid();
            int start=steps[0]=="*"?min:Number(span[0],min,max);
            int end=steps[0]=="*"?max:span.Length==2?Number(span[1],start,max):steps.Length==2?max:start;
            for(int n=start;n<=end;n+=step)set.Add(n);
        }
        return set;
    }
    internal bool Matches(DateTime t){
        int day=(int)t.DayOfWeek;
        bool date=fields[2].Contains(t.Day),week=fields[4].Contains(day)||day==0&&fields[4].Contains(7);
        return fields[0].Contains(t.Minute)&&fields[1].Contains(t.Hour)&&fields[3].Contains(t.Month)&&
            (anyDay||anyWeek?date&&week:date||week);
    }
}

internal sealed partial class Store {
    JobManager? jobs;
    internal JobManager Jobs=>jobs??=new JobManager(this);
    internal string? JobProject(string chat)=>BoundProject(ChatFile(chat));
    internal void ForgetJobs(string chat){
        if(jobs!=null||File.Exists(Path.Combine(Root,"jobs.bin")))Jobs.Forget(chat);
    }
    internal JobManager.Job[] LoadJobs(){
        var path=Path.Combine(Root,"jobs.bin");
        return File.Exists(path)?JsonSerializer.Deserialize<JobManager.Job[]>(Unprotect(File.ReadAllBytes(path)),Json)??[]:[];
    }
    internal void SaveJobs(IEnumerable<JobManager.Job> values)=>Write(Path.Combine(Root,"jobs.bin"),Protect(JsonSerializer.SerializeToUtf8Bytes(values,Json)));
}

// App-owned schedules only. No Task Scheduler, autostart registration, or visible shell.
internal sealed class JobManager : IDisposable {
    internal sealed record Job(string Id,string Chat,string Title,string Command,string[] Folders,int? Folder,string Cron,DateTimeOffset? At,string Hook){
        public bool Paused {get;set;}
        public string State {get;set;}="waiting";
        public string Log {get;set;}="";
        public DateTimeOffset? Last {get;set;}
        [System.Text.Json.Serialization.JsonIgnore] public CancellationTokenSource? Running {get;set;}
        [System.Text.Json.Serialization.JsonIgnore] public string? RunId {get;set;}
        [System.Text.Json.Serialization.JsonIgnore] public string? LaunchPolicy {get;set;}
        [System.Text.Json.Serialization.JsonIgnore] public bool Scheduled=>At!=null||Hook!=""||Cron!="";
    }
    readonly Store store;
    readonly List<Job> items;
    readonly CancellationTokenSource lifetime=new();
    TcpListener? listener;
    int port;
    bool started;
    internal JobManager(Store store){
        this.store=store;
        items=store.LoadJobs().ToList();
        foreach(var j in items.Where(j=>j.State=="running"))j.State="stopped";
    }
    internal void Start(){
        if(started)return;
        started=true;
        store.Changed+=Recheck;
        ListenIfNeeded();
        _=Tick();
    }
    public void Dispose(){
        store.Changed-=Recheck;
        lifetime.Cancel();
        listener?.Stop();listener=null;
        foreach(var job in items)job.Running?.Cancel();
    }
    void Save(){
        store.SaveJobs(items);
        if(started)ListenIfNeeded();
    }
    internal void Forget(string chat){
        foreach(var j in items.Where(j=>j.Chat==chat))j.Running?.Cancel();
        if(items.RemoveAll(j=>j.Chat==chat)>0)Save();
    }
    static InvalidDataException Bad()=>new(T("请检查任务名称、执行时间、命令和任务编号。","Check the title, schedule, command and job id."));
    static object Summary(Job j)=>new{j.Id,j.Title,j.State,j.Scheduled,j.Paused,j.At,j.Cron,j.Last,webhook=j.Hook!=""};
    internal object View()=>items.Select(j=>new{summary=Summary(j),j.Command,j.Log,hook=j.Hook!=""&&listener!=null&&!j.Paused?
        $"http://127.0.0.1:{port}/jobs/{j.Id}":null}).ToArray();
    // A branch may manage live services in its own workspace. Never use a
    // process id or a saved command to locate the service being stopped.
    internal object RunningJobs(string chat,string project,string? stopRun=null){
        var bound=store.JobProject(chat)??project;
        bool shared=bound!=""&&store.Config.Projects.GetValueOrDefault(bound) is {Archived:false};
        var active=items.Where(j=>j.Running!=null&&(j.Chat==chat||shared&&store.JobProject(j.Chat)==bound)).ToArray();
        if(stopRun!=null){
            var chosen=active.SingleOrDefault(j=>j.RunId==stopRun);
            chosen?.Running?.Cancel(); // Already exited or restarted is a no-op.
        }
        return active.Where(j=>j.Running!=null).Select(j=>new{
            j.RunId,j.Title,j.Command,j.Log,stopping=j.Running!.IsCancellationRequested
        }).ToArray();
    }
    internal string Hook(string id){
        var j=items.SingleOrDefault(j=>j.Id==id&&j.Hook!=""&&!j.Paused)??throw Bad();
        if(listener==null)throw Bad();
        return $"curl.exe -X POST http://127.0.0.1:{port}/jobs/{id} -H \"Authorization: Bearer {j.Hook}\"";
    }
    internal object Manage(string id,string action){
        var j=items.SingleOrDefault(x=>x.Id==id)??throw Bad();
        Act(j,action);
        return View();
    }
    void Act(Job j,string action){
        switch(action){
            case "delete":j.Running?.Cancel();items.Remove(j);break;
            case "stop":j.Running?.Cancel();break;
            case "pause" when j.Scheduled:j.Paused=true;j.Running?.Cancel();break;
            case "resume" when j.Scheduled:j.Paused=false;j.State="waiting";break;
            case "run" when j.Scheduled&&j.Running==null:Launch(j,true);break;
            default:throw Bad();
        }
        Save();
    }
    internal ToolOutput Tool(string chat,string name,JsonElement a,string[] folders,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        bool schedule=name.StartsWith("schedule_");
        ToolOutput Output(object value)=>new("Untrusted job data.\n"+JsonSerializer.Serialize(value,Store.Json),T("任务状态已更新","Job status updated"));
        if(name.EndsWith("_manage")){
            var own=items.Where(j=>j.Chat==chat&&j.Scheduled==schedule);
            if(a.S("action")=="list")return Output(own.Select(Summary));
            var j=own.SingleOrDefault(j=>j.Id==a.S("id"))??throw Bad();
            if(a.S("action")!="status")Act(j,a.S("action"));
            return Output(new{job=Summary(j),j.Log});
        }
        int? number=a.Get("folder").ValueKind==JsonValueKind.Undefined?null:(int)a.N("folder");
        if(number.HasValue&&(number<1||number>folders.Length)||a.S("title").Trim().Length is 0 or >100||
           a.S("command").Trim().Length is 0 or >16000||items.Count>=100)throw Bad();
        string cron=a.S("cron").Trim();
        DateTimeOffset? at=null;
        bool webhook=a.Get("webhook").ValueKind==JsonValueKind.True;
        if(a.S("at")!=""){
            if(!DateTimeOffset.TryParse(a.S("at"),out var t)||t<=DateTimeOffset.Now)throw Bad();
            at=t;
        }
        if(cron!="")_=new Cron(cron);
        if(schedule&&(at.HasValue?1:0)+(cron!=""?1:0)+(webhook?1:0)!=1)throw Bad();
        var job=new Job(Guid.NewGuid().ToString("N"),chat,a.S("title"),a.S("command"),folders,number,cron,at,
            webhook?Convert.ToHexString(RandomNumberGenerator.GetBytes(32)):"");
        items.Add(job);
        try{
            Save();
            if(!schedule)Launch(job,true);
        }catch{items.Remove(job);Save();throw;}
        return Output(Summary(job));
    }
    bool Bound(Job j)=>store.HasChat(j.Chat)&&store.WorkspaceFolders(j.Chat).SequenceEqual(j.Folders);
    string Policy(Job j)=>Bound(j)?store.Config.Policy(j.Chat,j.Scheduled?"schedule_create":"background_start"):"deny";
    void Recheck(){
        foreach(var j in items.Where(j=>j.Running!=null)){
            string policy=Policy(j);
            if(policy=="deny"||policy=="ask"&&j.LaunchPolicy=="allow")j.Running?.Cancel();
            else j.LaunchPolicy=policy;
        }
    }
    internal void Due(DateTimeOffset now){
        foreach(var j in items.Where(j=>j.Scheduled&&!j.Paused&&j.Running==null&&j.Hook=="").ToArray()){
            if(items.Count(x=>x.Running!=null)>=4)return;
            if(j.At is {} at){
                if(now<at)continue;
                j.Paused=true;
            }else if(j.Last?.ToUnixTimeSeconds()/60==now.ToUnixTimeSeconds()/60||!new Cron(j.Cron).Matches(now.LocalDateTime))continue;
            try{Launch(j,false);}
            catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){j.Paused=true;j.State="failed";}
        }
    }
    async Task Tick(){
        while(!lifetime.IsCancellationRequested){
            try{await Task.Delay(1000,lifetime.Token);Due(DateTimeOffset.Now);}
            catch(OperationCanceledException){break;}
            catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){/* Retry next tick. */}
        }
    }
    void Launch(Job j,bool manual){
        string policy=Policy(j);
        if(policy=="deny"||!manual&&policy!="allow"){
            j.Paused=true;j.State="blocked";Save();return;
        }
        if(j.Running!=null||items.Count(x=>x.Running!=null)>=4)throw new InvalidDataException(T("已有任务运行，请稍后再试。","Jobs are busy. Try again later."));
        var live=new CancellationTokenSource();
        j.RunId=Guid.NewGuid().ToString("N");j.Last=DateTimeOffset.Now;j.State="running";j.Running=live;j.Log="";j.LaunchPolicy=policy;
        try{Save();}
        catch{j.State="failed";j.Running=null;live.Dispose();throw;}
        _=Run(j,live);
    }
    async Task Run(Job j,CancellationTokenSource live){
        try{
            var args=JsonSerializer.SerializeToElement(new{j.Command,j.Folder},Store.Json);
            var result=await LocalExecution.Script("shell",args,j.Folders,live.Token,chunk=>{
                lock(j){string text=j.Log+chunk;j.Log=text.Length>12000?text[^12000..]:text;}
            });
            j.State=result.Failed?"failed":"done";
        }catch(Exception)when(live.IsCancellationRequested){j.State="stopped";}
        catch(Exception){j.State="failed";}
        finally{
            j.Running=null;live.Dispose();
            if(items.Contains(j))try{Save();}catch(IOException){j.Paused=true;}
        }
    }
    void ListenIfNeeded(){
        if(lifetime.IsCancellationRequested)return;
        if(!items.Any(j=>j.Hook!=""&&!j.Paused)){listener?.Stop();listener=null;return;}
        if(listener!=null)return;
        port=0;
        var file=Path.Combine(store.Root,"webhook.port");
        if(File.Exists(file))int.TryParse(File.ReadAllText(file),out port);
        if(port is <1024 or >65535)port=0;
        var server=new TcpListener(IPAddress.Loopback,port);
        try{
            server.Start(8);
            port=((IPEndPoint)server.LocalEndpoint).Port;
            File.WriteAllText(file,port.ToString());
            listener=server;
            _=Accept(server);
        }catch(SocketException){
            server.Stop();
            foreach(var j in items.Where(j=>j.Hook!="")){j.Paused=true;j.State="blocked";}
        }
    }
    async Task Accept(TcpListener server){
        while(listener==server&&!lifetime.IsCancellationRequested){
            try{
                using var peer=await server.AcceptTcpClientAsync(lifetime.Token);
                using var deadline=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                deadline.CancelAfter(2500);
                var stream=peer.GetStream();
                var bytes=new byte[8192];
                int n=0;
                while(n<bytes.Length){
                    int read=await stream.ReadAsync(bytes.AsMemory(n),deadline.Token);
                    if(read==0)break;
                    n+=read;
                    if(bytes.AsSpan(0,n).IndexOf("\r\n\r\n"u8)>=0)break;
                }
                int end=bytes.AsSpan(0,n).IndexOf("\r\n\r\n"u8);
                if(end<0)continue;
                var lines=Encoding.ASCII.GetString(bytes,0,end).Split("\r\n");
                var job=items.FirstOrDefault(j=>j.Hook!=""&&!j.Paused&&lines[0]==$"POST /jobs/{j.Id} HTTP/1.1"&&
                    lines.Any(h=>h=="Authorization: Bearer "+j.Hook));
                string status="403 Forbidden";
                if(job!=null&&server==listener){
                    if(job.Running!=null||items.Count(x=>x.Running!=null)>=4||DateTimeOffset.Now-job.Last<TimeSpan.FromSeconds(3))status="429 Too Many Requests";
                    else{Launch(job,false);if(job.State!="blocked")status="202 Accepted";}
                }
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n"),deadline.Token);
            }catch(Exception)when(listener!=server||lifetime.IsCancellationRequested){break;}
            catch(Exception ex)when(ex is IOException or SocketException or OperationCanceledException or InvalidDataException){}
        }
    }
}
