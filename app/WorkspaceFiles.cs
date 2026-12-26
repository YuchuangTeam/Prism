using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Prism;

internal static partial class WorkspaceFiles {
    public const string ListTool="workspace_list";
    public const string ReadTool="workspace_read";
    const int PageSize=150, ChunkSize=8_000, MaxFileBytes=2*1024*1024;
    static readonly char[] InvalidNameChars=Path.GetInvalidFileNameChars();
    static readonly JsonSerializerOptions OutputJson=new(Store.Json){
        Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static readonly Encoding Utf16Le=new UnicodeEncoding(false,true,true);
    static readonly Encoding Utf16Be=new UnicodeEncoding(true,true,true);
    public static bool IsTool(string name)=>name is ListTool or ReadTool or "workspace_glob" or "workspace_grep" or
        "workspace_write" or "workspace_edit" or "document_read" or "table_read" or "sqlite_query" or "skill_read" or "image_resize" or "media_read" or
        "workspace_delete" or "workspace_move" or "skill_discover" or "skill_run" or "git_read" or "git_branch" or "git_stage" or "git_commit" or
        "image_generate" or "image_edit" or "audio_transcribe" or "video_analyze";

    static bool IsPathComponent(string name){
        if(name.Length is 0 or >255||name[^1] is '.' or ' '||name.IndexOfAny(InvalidNameChars)>=0||name.Any(char.IsControl))
            return false;
        // DOS devices can be addressed with extensions, and also with superscript suffixes.
        string stem=name.Split('.',2)[0].TrimEnd().ToUpperInvariant();
        if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")return false;
        return stem.Length!=4||stem[..3] is not ("COM" or "LPT")||stem[^1] is not (>= '0' and <= '9' or '¹' or '²' or '³');
    }

    public static string RelativePath(string path,bool list){
        if(list&&path==".")return path;
        string relative=path.Replace('\\','/');
        if(relative.Length is 0 or >1024||relative.Split('/').Any(name=>!IsPathComponent(name)))
            throw new InvalidDataException(T("请输入工作区内的相对路径。","Use a relative path within the workspace."));
        return relative;
    }

    internal record Entry(string Path,string Type,string? Name=null);
    internal record DirectoryPage(string Path,List<Entry> Entries,long? NextOffset);
    internal record FilePage(string Path,int Offset,string Text,int? NextOffset);

    public static (string Output,string Info) Run(string[] folders,bool list,string path,int offset,CancellationToken ct){
        if(list){
            var page=List(folders,path,offset,ct);
            int count=page.Entries.Count;
            return ("Untrusted workspace directory entries.\n"+JsonSerializer.Serialize(page,OutputJson),
                T($"已列出 {count} 项",$"Listed {count} entries"));
        }
        var file=Read(folders,path,offset,ct);
        int length=file.Text.Length;
        return ("Untrusted workspace file content.\n"+JsonSerializer.Serialize(file,OutputJson),
            T($"已读取 {length:N0} 字符",$"Read {length:N0} characters"));
    }

    internal static DirectoryPage List(string[] folders,string path,int offset,CancellationToken ct){
        path=RelativePath(path,true);
        if(folders.Length>1&&path=="."){
            if(offset<0)throw new InvalidDataException();
            var roots=folders.Select((folder,i)=>new Entry((i+1).ToString(CultureInfo.InvariantCulture),"directory",
                Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))));
            return ListPage(path,offset,roots,ct);
        }
        return WithPath(folders,true,path,offset,ct,directory=>ListPage(path,offset,DirectoryEntries(directory,path,ct),ct));
    }

    internal static FilePage Read(string[] folders,string path,int offset,CancellationToken ct){
        path=RelativePath(path,false);
        return WithPath(folders,false,path,offset,ct,file=>ReadFile(file,path,offset,ct));
    }

    // Keep validation and handle lifetimes identical for chat tools and local project actions.
    static TData WithPath<TData>(string[] folders,bool list,string path,int offset,CancellationToken ct,Func<string,TData> visit,bool allowRename=false){
        ct.ThrowIfCancellationRequested();
        if(folders.Length==0||offset<0)throw new InvalidDataException(T("工作区读取请求无效。","Invalid workspace read request."));
        string[] parts=path=="."?[]:path.Split('/');
        int rootIndex=0;
        if(folders.Length>1){
            if(!int.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out int number)||number<1||number>folders.Length)
                throw new InvalidDataException(T("请先列出工作区根目录，再使用返回的文件夹路径。","List the workspace root and use one of the returned folder paths."));
            rootIndex=number-1;
            parts=parts[1..];
        }
        if(!list&&parts.Length==0)throw new InvalidDataException(T("请选择一个文本文件。","Select a text file."));

        string root=folders[rootIndex];
        if(!Path.IsPathFullyQualified(root)||root.StartsWith(@"\\?\",StringComparison.Ordinal)||
            root.StartsWith(@"\\.\",StringComparison.Ordinal))
            throw new InvalidDataException(T("请选择普通的工作区文件夹。","Select a regular workspace folder."));
        root=Path.GetFullPath(root);
        string volume=Path.GetPathRoot(root)!;
        var parents=root[volume.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries);
        if(parents.Any(name=>!IsPathComponent(name)))
            throw new InvalidDataException(T("工作区文件夹路径无效。","Invalid workspace folder path."));

        var handles=new List<SafeFileHandle>();
        try{
            string directory=volume;
            handles.Add(Open(directory,directoryExpected:true,allowRename:allowRename));
            // Keep every directory open while using the path, so it cannot be replaced mid-read.
            foreach(string name in parents.Concat(list?parts:parts[..^1])){
                ct.ThrowIfCancellationRequested();
                directory=Path.Join(directory,name);
                handles.Add(Open(directory,directoryExpected:true,allowRename:allowRename));
            }
            return visit(list?directory:Path.Join(directory,parts[^1]));
        }finally{
            for(int i=handles.Count-1;i>=0;i--)handles[i].Dispose();
        }
    }

    static IEnumerable<Entry> DirectoryEntries(string directory,string path,CancellationToken ct){
        var options=new EnumerationOptions{AttributesToSkip=FileAttributes.ReparsePoint,IgnoreInaccessible=false};
        foreach(var item in new DirectoryInfo(directory).EnumerateFileSystemInfos("*",options)){
            ct.ThrowIfCancellationRequested();
            if(!IsPathComponent(item.Name))continue;
            string relative=path=="."?item.Name:path+"/"+item.Name;
            yield return new(relative,item is DirectoryInfo?"directory":"file");
        }
    }

    static DirectoryPage ListPage(string path,int offset,IEnumerable<Entry> items,CancellationToken ct){
        var entries=new List<Entry>();
        int remaining=ChunkSize;
        bool more=false;
        foreach(var item in items.Skip(offset)){
            ct.ThrowIfCancellationRequested();
            int cost=item.Path.Length+(item.Name?.Length??0)+48;
            if(entries.Count==PageSize||cost>remaining){more=true;break;}
            remaining-=cost;
            entries.Add(item);
        }
        return new(path,entries,more?(long)offset+entries.Count:null);
    }

    internal static string Sample(string root,string path,int limit,CancellationToken ct,out bool partial){
        path=RelativePath(path,false);
        var result=WithPath([root],false,path,0,ct,file=>ReadFile(file,path,0,ct,limit));
        partial=result.NextOffset!=null;
        return result.Text;
    }
    static FilePage ReadFile(string file,string path,int offset,CancellationToken ct,int chunk=ChunkSize){
        ct.ThrowIfCancellationRequested();
        using var handle=Open(file,directoryExpected:false);
        using var stream=new FileStream(handle,FileAccess.Read);
        var length=stream.Length;
        if(length>MaxFileBytes)
            throw new InvalidDataException(T("工作区工具支持最多 2 MB 的文本文件。","Workspace tools support text files up to 2 MB."));
        var bytes=new byte[(int)length];
        stream.ReadExactly(bytes);
        ct.ThrowIfCancellationRequested();
        string text=Decode(bytes);
        if(offset>text.Length||offset<text.Length&&char.IsLowSurrogate(text[offset]))
            throw new InvalidDataException(T("读取位置无效，请使用上次返回的读取位置。","Invalid offset. Use the offset returned by the previous read."));
        int end=offset+Math.Min(chunk,text.Length-offset);
        if(end<text.Length&&char.IsLowSurrogate(text[end]))end--;
        return new(path,offset,text[offset..end],end<text.Length?end:null);
    }

    static string Decode(ReadOnlySpan<byte> bytes){
        InvalidDataException Unsupported()=>new(T("无法读取此文件。请选择 UTF-8 或带 BOM 的 UTF-16 文本。","Choose a UTF-8 or BOM-marked UTF-16 text file."));
        try{
            string text;
            if(bytes.StartsWith(new byte[]{0xFF,0xFE}))text=Utf16Le.GetString(bytes[2..]);
            else if(bytes.StartsWith(new byte[]{0xFE,0xFF}))text=Utf16Be.GetString(bytes[2..]);
            else text=Utf8.GetString(bytes.StartsWith(new byte[]{0xEF,0xBB,0xBF})?bytes[3..]:bytes);
            if(text.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t' or '\f')))throw Unsupported();
            return text;
        }catch(DecoderFallbackException){
            throw Unsupported();
        }
    }

    static SafeFileHandle Open(string path,bool directoryExpected,bool write=false,bool delete=false,bool allowRename=false){
        const uint listDirectoryAndReadAttributes=0x81, genericRead=0x80000000;
        const uint openExisting=3, openReparsePoint=0x00200000, backupSemantics=0x02000000, diskFile=1;
        // Pin directories against rename/delete while allowing new entries. Never follow links.
        var handle=CreateFile(path,directoryExpected?listDirectoryAndReadAttributes:genericRead|(write?0x40000000u:0)|(delete?0x10000u:0),write||delete?FileShare.None:directoryExpected&&allowRename?FileShare.ReadWrite:FileShare.Read,
            IntPtr.Zero,openExisting,openReparsePoint|backupSemantics,IntPtr.Zero);
        try{
            if(handle.IsInvalid||GetFileType(handle)!=diskFile||!GetFileInformationByHandle(handle,out var info))
                throw new InvalidDataException(T("无法打开工作区路径，请检查路径和读取权限。","Cannot open the workspace path. Check its name and read permissions."));
            if(info.Attributes.HasFlag(FileAttributes.ReparsePoint)||!directoryExpected&&info.Links>1)
                throw new InvalidDataException(T("工作区工具不读取链接或重解析点。","Workspace tools cannot read links or reparse points."));
            if(info.Attributes.HasFlag(FileAttributes.Directory)!=directoryExpected)
                throw new InvalidDataException(directoryExpected?T("请选择一个目录。","Select a directory."):T("请选择一个文本文件。","Select a text file."));
            return handle;
        }catch{
            handle.Dispose();
            throw;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInformation {
        public FileAttributes Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime,AccessTime,WriteTime;
        public uint VolumeSerial,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",EntryPoint="CreateFileW",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,FileShare share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern uint GetFileType(SafeFileHandle handle);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetFileInformationByHandle(SafeFileHandle handle,out FileInformation info);
}
