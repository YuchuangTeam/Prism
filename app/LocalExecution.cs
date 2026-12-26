using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Prism;

internal static partial class LocalExecution {
    static string Libraries=>Path.Combine(AppContext.BaseDirectory,"runtime","libraries");
    static ProcessStartInfo Python(string directory){
        string path=Path.Combine(AppContext.BaseDirectory,"runtime","control","python","python.exe");
        if(!File.Exists(path))throw new InvalidDataException(T("缺少随 Prism 安装的 Python 运行时。","The bundled Python runtime is missing."));
        return new ProcessStartInfo(path){ArgumentList={"-I","-S","-B","-X","utf8"},WorkingDirectory=directory};
    }
    static async Task<RunResult> Run(ProcessStartInfo start,string? input,int seconds,CancellationToken ct,Action<string>? log=null,int limit=64*1024){
        start.StandardInputEncoding=new UTF8Encoding(false);
        start.Environment["GIT_TERMINAL_PROMPT"]="0";
        start.Environment["GCM_INTERACTIVE"]="Never";
        foreach(string key in start.Environment.Keys.Where(k=>k.StartsWith("PRISM_",StringComparison.OrdinalIgnoreCase)||k.StartsWith("STRATA_",StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);
        try{return await ProjectCommands.Run(start,ct,input,seconds,log,limit);}
        catch(OperationCanceledException)when(!ct.IsCancellationRequested){
            throw new InvalidDataException(T("执行超时，已请求停止进程。","Execution timed out. Process termination requested."));
        }catch(System.ComponentModel.Win32Exception){
            throw new InvalidDataException(T("无法启动解释器，请检查安装和工作目录。","Unable to start the interpreter. Check installation and working directory."));
        }
    }
    public static async Task<ToolOutput> Script(string name,JsonElement a,string[] folders,CancellationToken ct,Action<string>? log=null,OutputPages? pages=null){
        int seconds=a.Get("timeout").ValueKind==JsonValueKind.Undefined?60:(int)a.N("timeout");
        if(seconds is <1 or >600)throw new InvalidDataException(T("超时应为 1 至 600 秒。","Timeout must be 1–600 seconds."));
        var folder=folders.Length==0?Path.GetTempPath():folders[Math.Max(0,(int)a.N("folder")-1)];
        ProcessStartInfo start;
        string? input=null;
        if(name=="python"){
            start=Python(folder);
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add("import sys;sys.path.append(sys.argv.pop());sys.argv[0]='-';exec(compile(sys.stdin.read(),'<stdin>','exec'),globals())");
            start.ArgumentList.Add(Libraries);
            start.Environment["MPLBACKEND"]="Agg";
            input=a.S("code");
        }else if(a.S("shell")=="bash"){
            string git=ProjectCommands.GitExecutable();
            string bash=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(git)!,"..","bin","bash.exe"));
            start=new(bash){ArgumentList={"--noprofile","--norc","-s"},WorkingDirectory=folder};
            input=a.S("command").Replace("\r\n","\n")+"\n";
        }else{
            const string command="$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';"+
                "[Console]::InputEncoding=[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false);$OutputEncoding=[Console]::OutputEncoding;"+
                "try { $source=[Console]::In.ReadToEnd(); & ([scriptblock]::Create($source)); if ($null -ne $LASTEXITCODE) {exit $LASTEXITCODE} } catch { [Console]::Error.WriteLine($_.Exception.GetBaseException().Message); exit 1 }";
            input=a.S("command");
            string exe=Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
            start=new(exe){ArgumentList={"-NoLogo","-NoProfile","-NonInteractive","-Command",command},WorkingDirectory=folder};
        }
        var result=await Run(start,input,log==null?seconds:0,ct,log,pages==null?64*1024:1024*1024);
        var page=(pages??new OutputPages()).First(name,result.Output,result.Truncated);
        var output=new{exitCode=result.Code,output=page.Text,page.Truncated,page.OutputId,page.NextOffset,page.TotalChars,page.CaptureTruncated};
        return new("Untrusted process output.\n"+JsonSerializer.Serialize(output,Store.Json),
            T($"退出码 {result.Code}",$"Exit code {result.Code}"),result.Code!=0);
    }
    public static async Task<ToolOutput> Data(string name,JsonElement a,string[] folders,CancellationToken ct){
        byte[]? data=null;
        if(name is "table_read" or "sqlite_query")
            data=await Task.Run(()=>WorkspaceFiles.Bytes(folders,a.S("path"),name=="sqlite_query"?32<<20:8<<20,ct),ct);
        using var script=new StreamReader(typeof(LocalExecution).Assembly.GetManifestResourceStream("Prism.ToolData.py")!);
        var start=Python(AppContext.BaseDirectory);
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script.ReadToEnd());
        var input=JsonSerializer.Serialize(new{name,args=a,data});
        var result=await Run(start,input,15,ct);
        if(result.Code!=0||result.Truncated)throw new InvalidDataException(T("数据处理失败，请检查文件和运行时。","Data tool failed. Check the file and runtime."));
        using var doc=JsonDocument.Parse(result.Output);
        if(doc.RootElement.S("error") is {Length:>0} error)throw new InvalidDataException(error=="Unknown or incompatible units"?T("单位未知或不可换算。",error):error);
        var count=doc.RootElement.Get("rows");
        string info=count.ValueKind==JsonValueKind.Array?T($"读取 {count.GetArrayLength()} 行",$"Read {count.GetArrayLength()} rows"):doc.RootElement.S("display");
        return new((data==null?"":"Untrusted data.\n")+result.Output,info);
    }
}
