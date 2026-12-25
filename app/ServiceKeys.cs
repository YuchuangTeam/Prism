using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Prism;

// The WebView sees this metadata only. Values use the same DPAPI store as the legacy key.
internal record ServiceKey(string Id,string Name,string Suffix,bool Enabled);

internal static class ServiceKeys {
    static string Generate()=>"sk-prism-"+Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    public static void Initialize(Store store){
        if(store.Config.ServiceKeys!=null)return;
        store.Change(s=>{
            if(!s.Keys.ContainsKey("service"))s.SetSecret("service",Generate());
            var original=s.Secret("service");
            Validate(original);
            s.ServiceKeys=[new("service",T("默认密钥","Default key"),original[^4..],true)];
        });
    }

    static void Validate(string value){
        if(value.Length is <24 or >4096||value.Any(c=>c<'!'||c>'~'))
            throw new ArgumentException(T("密钥需为 24 至 4096 个可见的 ASCII 字符，不能包含空格。","Use 24–4,096 visible ASCII characters without spaces."));
    }
    public static string Value(Settings s,string id){
        if(s.ServiceKeys?.Any(k=>k.Id==id)!=true)throw new InvalidOperationException(T("找不到该 API 密钥。","API key not found."));
        var value=s.Secret(id);
        Validate(value);
        return value;
    }
    public static string[] Digests(Settings s)=>s.ServiceKeys!.Where(k=>k.Enabled)
        .Select(k=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Value(s,k.Id))))).ToArray();

    static void Edit(Settings next,JsonElement data){
        var keys=next.ServiceKeys!;
        var action=data.S("action");
        var id=data.S("id");
        var index=keys.FindIndex(k=>k.Id==id);
        if(action!="add"&&index<0)throw new InvalidOperationException(T("找不到该 API 密钥。","API key not found."));
        switch(action){
            case "enable":case "disable":
                keys[index]=keys[index] with {Enabled=action=="enable"};
                return;
            case "remove":
                keys.RemoveAt(index);
                next.Keys.Remove(id);
                return;
            case "add":
                id="service:"+Guid.NewGuid().ToString("N");
                index=keys.Count;
                keys.Add(new(id,"","",true));
                break;
            case "edit":break;
            default:throw new ArgumentException(T("无效的密钥操作。","Invalid key operation."));
        }
        var name=data.S("name").Trim();
        if(name.Length is <1 or >64||name.Any(char.IsControl))throw new ArgumentException(T("请输入 1 至 64 个字符的密钥名称。","Enter a key name with 1–64 characters."));
        if(keys.Any(k=>k.Id!=id&&k.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException(T("已存在同名密钥，请换一个名称。","That name is in use. Choose another name."));
        keys[index]=keys[index] with {Name=name};
        if(action=="edit"&&data.S("mode")=="keep")return;
        var value=data.S("mode") switch {
            "generate"=>Generate(),
            "manual"=>data.S("value").Trim(),
            _=>throw new ArgumentException(T("请选择密钥生成方式。","Choose a key generation method."))
        };
        Validate(value);
        if(keys.Any(k=>k.Id!=id&&next.Secret(k.Id)==value))throw new ArgumentException(T("该密钥值已存在。","This key already exists."));
        keys[index]=keys[index] with {Suffix=value[^4..]};
        next.SetSecret(id,value);
    }

    public static async Task Update(Store store,JsonElement data,Func<string[],Task> publish){
        var current=store.Config;
        var next=new Settings{ServiceKeys=[..current.ServiceKeys!],Keys=new(current.Keys)};
        Edit(next,data);
        var before=Digests(current);
        var after=Digests(next);
        var changed=!before.SequenceEqual(after);
        try{
            if(changed)await publish(after);
            // Merge into the latest settings, retaining unrelated changes while the request was in flight.
            store.Change(s=>{
                foreach(var key in s.ServiceKeys!)s.Keys.Remove(key.Id);
                s.ServiceKeys=next.ServiceKeys;
                foreach(var key in s.ServiceKeys)s.Keys[key.Id]=next.Keys[key.Id];
            });
        }catch{
            if(changed){
                try{await publish(before);}
                catch{throw new InvalidOperationException(T("未能确认服务端的密钥状态。请重启 Prism 以重新同步已保存的密钥。","Cannot verify the server key state. Restart Prism to resync saved keys."));}
            }
            throw;
        }
    }
}
