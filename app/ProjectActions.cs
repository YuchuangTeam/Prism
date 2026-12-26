using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Prism;

internal sealed partial class Store {
    // Only the settings UI uses this entry point. Model tools always require a persisted chat binding.
    public string ProjectFolder(JsonElement p){
        string project=p.S("projectId");
        var saved=BoundProject(ChatFile(p.S("chatId")));
        long index=p.N("folder");
        if((saved!=null&&saved!=project)||Config.Projects.GetValueOrDefault(project) is not {Archived:false,Details:{} details}
            ||index<0||index>=details.Folders.Length)
            throw new InvalidOperationException(T("请在当前对话中选择工作区。","Choose a workspace in the current chat."));
        var root=details.Folders[index];
        if(!Path.IsPathFullyQualified(root)||!Directory.Exists(root)||!string.Equals(p.S("root"),root,StringComparison.Ordinal))
            throw new InvalidOperationException(T("工作区目录已变化或无法打开。","The workspace folder changed or is unavailable."));
        return root;
    }
}

internal record RunResult(int Code,string Output,bool Truncated);
internal static partial class ProjectCommands {
    public static string GitExecutable(){
        foreach(string basePath in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs")}){
            string file=Path.Combine(basePath,"Git","cmd","git.exe");
            if(File.Exists(file))return file;
        }
        throw new InvalidOperationException(T("请先安装 Git for Windows。","Install Git for Windows first."));
    }
    public static Task<RunResult> Git(string root,string action,CancellationToken ct){
        string[] args=action switch {
            "status"=>["status","--short","--branch"],
            "history"=>["log","-30","--date=short","--format=%h  %ad  %s"],
            "diff"=>["diff","--no-ext-diff","--no-textconv","--stat","HEAD","--"],
            "check"=>["diff","--check","HEAD","--"],
            "trees"=>["worktree","list","--porcelain"],
            _=>throw new ArgumentException()
        };
        return Command(root,ct,args);
    }
    internal static Task<RunResult> Command(string root,CancellationToken ct,params string[] args){
        // No implicit parent-repository discovery or interactive credential prompts.
        if(!Path.Exists(Path.Combine(root,".git")))throw new InvalidOperationException(T("请选择 Git 仓库的根目录。","Choose the root of a Git repository."));
        var start=new ProcessStartInfo(GitExecutable()){WorkingDirectory=root};
        foreach(var key in new[]{"GIT_DIR","GIT_WORK_TREE","GIT_INDEX_FILE","GIT_COMMON_DIR"})start.Environment.Remove(key);
        start.Environment["GIT_TERMINAL_PROMPT"]="0";
        start.Environment["GCM_INTERACTIVE"]="Never";
        start.Environment["GIT_OPTIONAL_LOCKS"]="0";
        foreach(string arg in new[]{"--no-pager","-c","core.fsmonitor=false","-c","core.quotePath=false"})start.ArgumentList.Add(arg);
        // Preserve repository commit and push checks for explicitly confirmed writes.
        if(args[0]!="commit"&&!args.Contains("push")){
            start.ArgumentList.Add("-c");start.ArgumentList.Add("core.hooksPath=NUL");
        }
        foreach(string arg in args)start.ArgumentList.Add(arg);
        return Run(start,ct);
    }
    internal static async Task<RunResult> Run(ProcessStartInfo start,CancellationToken ct,string? input=null,int seconds=600,Action<string>? log=null,int limit=64*1024){
        start.UseShellExecute=false;
        start.CreateNoWindow=true;
        start.RedirectStandardError=start.RedirectStandardOutput=start.RedirectStandardInput=true;
        start.StandardOutputEncoding=start.StandardErrorEncoding=Encoding.UTF8;
        ct.ThrowIfCancellationRequested();
        using var process=Process.Start(start)??throw new InvalidOperationException();
        // Window shutdown can stop the dispatcher before an awaited catch runs.
        // Terminate the owned background tree while the cancellation is delivered.
        using var shutdown=log==null?default:ct.Register(()=>{
            try{if(!process.HasExited)process.Kill(entireProcessTree:true);}
            catch(Exception ex)when(ex is InvalidOperationException or System.ComponentModel.Win32Exception or AggregateException){}
        });
        async Task Send(CancellationToken cancel){
            using var writer=process.StandardInput;
            if(input!=null)await writer.WriteAsync(input.AsMemory(),cancel);
        }
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        if(seconds>0)timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        bool truncated=false;
        async Task<string> Read(StreamReader reader){
            var text=new StringBuilder();
            var buffer=new char[4096];
            while(await reader.ReadAsync(buffer.AsMemory(),timeout.Token) is int n&&n>0){
                log?.Invoke(new string(buffer,0,n));
                int count=Math.Min(n,limit-text.Length);
                text.Append(buffer,0,count);
                if(n>count)truncated=true;
            }
            if(truncated&&text.Length>0&&char.IsHighSurrogate(text[^1]))text.Length--;
            return text.ToString();
        }
        var output=Read(process.StandardOutput);
        var error=Read(process.StandardError);
        try{
            await Task.WhenAll(output,error,Send(timeout.Token),process.WaitForExitAsync(timeout.Token)).WaitAsync(timeout.Token);
            ct.ThrowIfCancellationRequested();
            return new(process.ExitCode,((await output)+"\n"+(await error)).TrimEnd(),truncated);
        }catch{
            try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}
            throw;
        }
    }
}
