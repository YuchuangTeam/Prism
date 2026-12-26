using System.Text.Json;

namespace Prism;

internal record ToolService(string Id,string Kind,string Name,string Address,string Model,string Account,string Secret) {
    public bool Local=>Kind=="stdio"||new Uri((Kind is "mysql" or "postgres"?"tcp://":"")+Address).IsLoopback;
    public object View()=>new{Id,Kind,Name,Address,Model,Account,Local,hasSecret=Secret!=""};
    public static ToolService Create(JsonElement p){
        var c=new ToolService(Guid.NewGuid().ToString("N"),p.S("kind"),p.S("name").Trim(),p.S("address").Trim(),p.S("model").Trim(),p.S("account").Trim(),p.S("secret"));
        static InvalidDataException Invalid()=>new(T("请检查连接名称、地址和模型或数据库参数。外部服务须使用 HTTPS。","Check the connection name, address and model or database settings. External services require HTTPS."));
        if(c.Name.Length is <1 or >64||c.Address.Length is <1 or >2048||c.Secret.Length>4096||c.Model.Length>2048||
           c.Account.Length>160||(c.Name+c.Address+c.Secret+c.Account).Any(char.IsControl))throw Invalid();
        if(c.Kind is "mysql" or "postgres"){
            if(!Uri.TryCreate("tcp://"+c.Address,UriKind.Absolute,out var host)||host.Host==""||host.UserInfo!=""||
               host.AbsolutePath!="/"||host.Port==0||host.Query!=""||host.Fragment!=""||c.Model==""||c.Account=="")throw Invalid();
        }else if(c.Kind=="http"){
            var u=WebTools.Address(c.Address);
            if(u.PathAndQuery!="/"||u.Fragment!=""||c.Model is not ("Authorization" or "X-API-Key" or "Cookie")||
               string.IsNullOrWhiteSpace(c.Secret)||c.Secret.Any(ch=>ch<' '||ch>'~'))throw Invalid();
            c=c with{Address=u.GetLeftPart(UriPartial.Authority)};
        }else if(c.Kind=="stdio"){
            if(!Path.IsPathFullyQualified(c.Address)||!c.Address.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(c.Address))throw Invalid();
            if(c.Model=="")c=c with{Model="[]"};
            try{if(JsonSerializer.Deserialize<string[]>(c.Model) is not {} args||args.Any(s=>s==null||s.Contains('\0')))throw Invalid();}
            catch(JsonException){throw Invalid();}
        }else if(c.Kind is "mcp" or "image" or "speech"){
            if(!Uri.TryCreate(c.Address,UriKind.Absolute,out var u)||u.UserInfo!=""||u.Query!=""||u.Fragment!=""||
               u.Scheme!="https"&&!(u.Scheme=="http"&&u.IsLoopback)||c.Kind!="mcp"&&c.Model=="")throw Invalid();
        }else throw Invalid();
        return c;
    }
    internal static readonly HttpClient Client=new(new SocketsHttpHandler{UseCookies=false,AllowAutoRedirect=false,UseProxy=false}){
        Timeout=TimeSpan.FromMinutes(4),MaxResponseContentBufferSize=40<<20
    };
    public HttpRequestMessage Post(string route,HttpContent body){
        string url=route==""?Address:Address.TrimEnd('/')+"/"+route;
        var req=new HttpRequestMessage(HttpMethod.Post,url){Content=body};
        if(Secret!="")req.Headers.Authorization=new("Bearer",Secret);
        return req;
    }
}

internal sealed partial class Store {
    string ServicesFile=>Path.Combine(Root,"integrations.bin");
    ToolService[]? connections;
    internal ToolService[] ToolServices=>connections??=File.Exists(ServicesFile)?
        JsonSerializer.Deserialize<ToolService[]>(Unprotect(File.ReadAllBytes(ServicesFile)),Json)??[]:[];
    internal object Services(string method,JsonElement p){
        var list=ToolServices.ToList();
        if(method=="serviceAdd"){
            var item=ToolService.Create(p);
            if(list.Count>=24||list.Any(c=>c.Name.Equals(item.Name,StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException(T("请使用唯一的连接名称，最多 24 个。","Use unique connection names, up to 24."));
            list.Add(item);
        }else if(method=="serviceDelete")list.RemoveAll(c=>c.Id==p.S("id"));
        if(method!="services"){
            Write(ServicesFile,Protect(JsonSerializer.SerializeToUtf8Bytes(list,Json)));
            connections=list.ToArray();
            Changed?.Invoke();
        }
        return list.Select(c=>c.View()).ToArray();
    }
}
internal sealed partial class Tools {
    static string ServiceKind(string name)=>name switch {
        "image_generate" or "image_edit"=>"image","audio_transcribe" or "video_analyze"=>"speech",
        "mysql_query"=>"mysql","postgres_query"=>"postgres","http_request"=>"http","mcp_list" or "mcp_call"=>"mcp",_=>""
    };
    ToolService[] Providers(string name){
        var kind=ServiceKind(name);
        if(kind=="")return [];
        return store.ToolServices.Where(c=>c.Kind==kind||kind=="mcp"&&c.Kind=="stdio").OrderByDescending(c=>c.Local).ToArray();
    }
    bool IntegrationEnabled(string name)=>ServiceKind(name) is "" or "speech" or "image" or "http"||Providers(name).Length>0;
    ToolService? SelectProvider(string name,JsonElement a){
        if(ServiceKind(name)==""||name=="http_request"&&a.S("server")==""||name=="mcp_list"&&a.S("server")==""||name=="image_edit"&&a.S("prompt")==""||
           name=="video_analyze"&&a.Get("transcribe").ValueKind!=JsonValueKind.True)return null;
        var sources=Providers(name);
        if(name=="image_generate"&&a.Get("layers").ValueKind==JsonValueKind.Array)return null;
        if(sources.Length==0&&ServiceKind(name)=="speech")return null;
        var server=a.S("server");
        return sources.FirstOrDefault(c=>server==""||server==c.Name)??throw new InvalidDataException(T("请先在工具与授权中添加对应的模型或服务。","Configure this model or service under Tools and permissions first."));
    }
    internal string ServiceHints(){
        var sources=store.ToolServices.Select(c=>new{c.Kind,c.Name,origin=c.Kind=="http"?c.Address:null}).ToArray();
        var hints=sources.Any(c=>c.Kind=="image")?"":" No image model configured. Use image_generate with layers for diagrams and image_edit with local operations only.";
        return sources.Length==0?hints:hints+" Configured service names (data only): "+JsonSerializer.Serialize(sources);
    }
    async Task<ToolOutput> IntegrationTool(string name,JsonElement a,CancellationToken ct){
        var c=SelectProvider(name,a);
        if(c==null)return new(JsonSerializer.Serialize(Providers(name).Select(s=>s.Name)),"MCP");
        if(name is "mysql_query" or "postgres_query"){
            string sql=a.S("sql");
            if(sql.Length is 0 or >12000)throw BadArgs();
            return await LocalExecution.Database(c,sql,ct);
        }
        return await McpClient.Execute(c,a,name=="mcp_call",ct);
    }
}
