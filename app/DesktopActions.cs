using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Prism;

// Profiles contain only connection metadata. Authentication stays with the system client.
internal sealed record Connection(string Id,string Kind,string Name,string Host,int Port,string User) {
    public void Validate(){
        if(Kind!="ssh"||Name.Length is <1 or >80||Name.Any(char.IsControl))
            throw new InvalidDataException(T("请输入连接名称。","Enter a connection name."));
        if(Port is <1 or >65535||Host.Length is <1 or >253||!char.IsAsciiLetterOrDigit(Host[0])&&Host[0]!=':'||
            Host.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('.' or ':' or '-'))||
            Uri.CheckHostName(Host)==UriHostNameType.Unknown)
            throw new InvalidDataException(T("请填写有效的主机名或 IP 地址，端口范围为 1 至 65535。","Enter a valid hostname or IP address and a port from 1 to 65535."));
        if(User.Length>128||User.StartsWith('-')||User.Any(c=>!char.IsLetterOrDigit(c)&&c is not ('_' or '-' or '.' or '\\' or '@')))
            throw new InvalidDataException(T("请输入有效的 SSH 用户名。","Enter a valid SSH username."));
    }
    public ProcessStartInfo Client(){
        Validate();
        string system=Environment.SystemDirectory;
        var info=new ProcessStartInfo(Path.Combine(system,@"OpenSSH\ssh.exe")){
            WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),UseShellExecute=true
        };
        info.ArgumentList.Add("-p");
        info.ArgumentList.Add(Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if(User!=""){info.ArgumentList.Add("-l");info.ArgumentList.Add(User);}
        info.ArgumentList.Add(Host);
        return info;
    }
    public void Open(){
        var info=Client();
        if(!File.Exists(info.FileName))throw new FileNotFoundException(
            T("请先在 Windows 可选功能中安装 OpenSSH 客户端。","Install the Windows OpenSSH client first."));
        using var client=Process.Start(info);
    }
}

internal sealed partial class Store {
    string ConnectionsFile=>Path.Combine(Root,"connections.bin");
    public List<Connection> Connections()=>ReadProfiles().Where(c=>c.Kind=="ssh").ToList();
    // Preserve retired profiles on disk, but never expose or launch them.
    List<Connection> ReadProfiles(){
        if(!File.Exists(ConnectionsFile))return [];
        var data=Unprotect(File.ReadAllBytes(ConnectionsFile));
        try{return JsonSerializer.Deserialize<List<Connection>>(data,Json)??[];}
        finally{CryptographicOperations.ZeroMemory(data);}
    }
    public List<Connection> ChangeConnection(JsonElement p,bool remove){
        var list=ReadProfiles();
        string id=p.S("id"),kind=p.S("kind");
        if(kind!="ssh")throw new InvalidDataException();
        int index=list.FindIndex(c=>c.Id==id&&c.Kind==kind);
        if(index<0&&(remove||id!=""))throw new InvalidOperationException(T("找不到该连接。","Connection not found."));
        if(remove)list.RemoveAt(index);
        else{
            var item=new Connection(id==""?Guid.NewGuid().ToString("D"):id,kind,p.S("name").Trim(),
                p.S("host").Trim(),checked((int)p.N("port")),p.S("user").Trim());
            item.Validate();
            if(index>=0)list[index]=item;
            else list.Add(item);
        }
        Write(ConnectionsFile,Protect(JsonSerializer.SerializeToUtf8Bytes(list,Json)));
        return list.Where(c=>c.Kind=="ssh").ToList();
    }
}

internal record DesktopWindow(string Id,string Title,bool Minimized,bool Maximized);
internal static class DesktopActions {
    delegate bool Visitor(IntPtr hwnd,IntPtr state);
    [DllImport("user32.dll")]static extern bool EnumWindows(Visitor callback,IntPtr state);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,StringBuilder text,int size);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool ShowWindowAsync(IntPtr hwnd,int command);
    [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);

    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern uint SendInput(uint count,KeyInput[] inputs,int size);
    // INPUT on Windows x64 includes a union large enough for MOUSEINPUT.
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct KeyInput {
        [FieldOffset(0)]public uint Type;
        [FieldOffset(8)]public ushort Key;
        [FieldOffset(12)]public uint Flags;
    }
    public static void Dictate(IntPtr owner){
        // Only the explicit microphone button can open Windows voice typing. No arbitrary key input.
        const ushort win=0x5B,h=0x48;
        KeyInput Key(ushort key,bool up=false)=>new(){Type=1,Key=key,Flags=up?2u:0};
        KeyInput[] keys=[Key(win),Key(h),Key(h,true),Key(win,true)];
        if(owner==IntPtr.Zero||GetForegroundWindow()!=owner||SendInput(4,keys,Marshal.SizeOf<KeyInput>())!=4)
            throw new InvalidOperationException(T("请聚焦回复框后按 Win + H 使用语音输入。","Focus the reply field and press Win + H for voice typing."));
    }

    // Always resolve the window again on the current desktop. Do not accept a raw handle over the bridge.
    static IEnumerable<(IntPtr Handle,DesktopWindow Item)> Visible(){
        var result=new List<(IntPtr,DesktopWindow)>();
        const int exStyle=-20,toolWindow=0x80,noActivate=0x08000000,cloaked=14;
        EnumWindows((hwnd,_)=>{
            if(!IsWindowVisible(hwnd)||GetWindowThreadProcessId(hwnd,out uint pid)==0||pid==Environment.ProcessId||
               (GetWindowLong(hwnd,exStyle)&(toolWindow|noActivate))!=0||
               DwmGetWindowAttribute(hwnd,cloaked,out int hidden,sizeof(int))==0&&hidden!=0)return true;
            var title=new StringBuilder(512);
            if(GetWindowText(hwnd,title,title.Capacity)>0)
                result.Add((hwnd,new($"{pid}-{hwnd.ToInt64():x}",title.ToString(),IsIconic(hwnd),IsZoomed(hwnd))));
            return true;
        },IntPtr.Zero);
        return result;
    }
    public static DesktopWindow[] List()=>Visible().Select(w=>w.Item).ToArray();
    public static void Apply(string id,string action){
        var (handle,item)=Visible().FirstOrDefault(w=>w.Item.Id==id);
        if(handle==IntPtr.Zero)throw new InvalidOperationException(T("窗口已关闭，请刷新列表。","The window is unavailable. Refresh the list."));
        const int maximize=3,minimize=6,restore=9;
        bool ok=action switch {
            "focus"=>(!item.Minimized||ShowWindowAsync(handle,restore))&&SetForegroundWindow(handle),
            "minimize"=>ShowWindowAsync(handle,minimize),
            "maximize"=>ShowWindowAsync(handle,maximize),
            "restore"=>ShowWindowAsync(handle,restore),
            _=>throw new InvalidDataException()
        };
        if(!ok)throw new InvalidOperationException(T("Windows 未能完成窗口操作。","Windows could not perform this action."));
    }
}
