using System.Text.Json;

namespace Prism;

internal static partial class LocalExecution {
    static async Task<JsonElement> Worker(object payload,int timeout,CancellationToken ct){
        using var script=new StreamReader(typeof(LocalExecution).Assembly.GetManifestResourceStream("Prism.ToolRuntime.py")!);
        var start=Python(AppContext.BaseDirectory);
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(script.ReadToEnd());
        start.ArgumentList.Add(Libraries);
        var result=await Run(start,JsonSerializer.Serialize(payload,Store.Json),timeout,ct);
        if(result.Code!=0||result.Truncated)throw new InvalidDataException(T("工具运行失败或结果过大。","Worker failed or returned too much data."));
        var data=JsonSerializer.Deserialize<JsonElement>(result.Output);
        if(data.S("error") is {Length:>0} error)
            throw new InvalidDataException(error=="SELECT"?T("仅支持单条只读 SELECT。","Use one read-only SELECT."):T("执行失败。","Execution failed. ")+error);
        return data;
    }
    internal static async Task<ToolOutput> Sandbox(JsonElement a,CancellationToken ct){
        var code=a.S("code");
        if(code.Length is <1 or >64000)throw new InvalidDataException(T("请输入不超过 64000 字符的代码。","Enter up to 64000 characters of code."));
        var data=await Worker(new{kind="sandbox",code},6,ct);
        return new("Untrusted sandbox output.\n"+data.GetRawText(),T("沙箱执行完成","Sandbox finished"));
    }
    internal static async Task<ToolOutput> Database(ToolService service,string sql,CancellationToken ct){
        var uri=new Uri("tcp://"+service.Address);
        var data=await Worker(new{kind="database",sql,service=new{service.Kind,service.Model,service.Account,service.Secret,
            host=uri.DnsSafeHost,port=uri.Port>0?uri.Port:service.Kind=="mysql"?3306:5432,tls=!uri.IsLoopback}},18,ct);
        var rows=data.Get("rows").GetArrayLength();
        return new("Untrusted query result.\n"+data.GetRawText(),T($"读取 {rows} 行",$"Read {rows} rows"));
    }
    internal static async Task<byte[]> Edit(byte[]? bytes,JsonElement args,CancellationToken ct){
        var temp=Directory.CreateTempSubdirectory("PrismImage-");
        var target=Path.Combine(temp.FullName,"image.png");
        try{
            await Worker(new{kind="edit",bytes,args,target},40,ct);
            if(new FileInfo(target).Length>32<<20)throw new InvalidDataException(T("输出图片过大。","Output image too large."));
            return await File.ReadAllBytesAsync(target,ct);
        }finally{File.Delete(target);temp.Delete();}
    }
}
