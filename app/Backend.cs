using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Security.Cryptography;

namespace Prism;

internal sealed class Backend : IDisposable {
    readonly Process child = new();
    public HttpClient Client {get;} = Strata.LocalClient();
    readonly TaskCompletionSource<int> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task Ready=>ready.Task;
    public void Start(Store store) {
        var runtime=Path.Combine(AppContext.BaseDirectory,"runtime");
        var data=Path.Combine(Directory.GetParent(store.Root)!.FullName,"Backend");
        ServiceKeys.Initialize(store);
        var config=store.Config;
        var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var info=new ProcessStartInfo(Path.Combine(runtime,"node","node.exe")){
            WorkingDirectory=runtime,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true
        };
        info.ArgumentList.Add(Path.Combine(runtime,"prism.mjs"));info.ArgumentList.Add(data);
        info.Environment.Remove("NODE_OPTIONS");info.Environment.Remove("NODE_PATH");
        child.StartInfo=info;
        child.OutputDataReceived+=(_,e)=>{
            if(e.Data is string line&&line.StartsWith("PRISM_READY ")&&int.TryParse(line[12..],out var port)){
                Client.BaseAddress=new Uri($"http://127.0.0.1:{port}/");
                Client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",key);
                ready.TrySetResult(port);
            }
        };
        child.ErrorDataReceived+=(_,e)=>{if(e.Data!=null)Debug.WriteLine(e.Data);};
        child.EnableRaisingEvents=true;
        child.Exited+=(_,_)=>ready.TrySetException(new IOException(T("Prism 运行组件已退出，请检查安装文件。","Prism runtime stopped. Check your installation.")));
        child.Start();child.BeginErrorReadLine();child.BeginOutputReadLine();
        child.StandardInput.WriteLine(JsonSerializer.Serialize(new{secret=key,apiKeys=ServiceKeys.Digests(config),port=config.Port,lan=config.Lan}));
        child.StandardInput.Flush();
    }
    public void Dispose(){
        Client.Dispose();
        if(!child.HasExited){
            child.StandardInput.Close();
            if(!child.WaitForExit(47000))child.Kill(true);
        }
        child.Dispose();
    }
}
