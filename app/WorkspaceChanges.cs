using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Prism;

internal static partial class WorkspaceFiles {
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle file,int type,byte[] data,int size);

    // Operate on the validated file handle. Pin both parent paths, reject links,
    // and never replace a file that appeared at the destination during approval.
    internal static ToolOutput ChangeFile(string[] folders,string source,string? destination,CancellationToken ct)=>
        WithPath<ToolOutput>(folders,false,RelativePath(source,false),0,ct,file=>{
            using var handle=Open(file,false,delete:true);
            void Change(int type,byte[] data){
                ct.ThrowIfCancellationRequested();
                if(!SetFileInformationByHandle(handle,type,data,data.Length))
                    throw new InvalidDataException(T("文件被占用、目标已存在或没有操作权限。","File in use, destination exists or access denied.")+" ("+Marshal.GetLastWin32Error()+")");
            }
            if(destination==null){
                Change(4,[1]); // FileDispositionInfo
                return new(JsonSerializer.Serialize(new{deleted=source},OutputJson),T("已删除文件","File deleted"));
            }
            return WithPath<ToolOutput>(folders,false,RelativePath(destination,false),0,ct,target=>{
                // FILE_RENAME_INFO has a naturally aligned HANDLE and UTF-16 name.
                int length=2*IntPtr.Size;
                var bytes=Encoding.Unicode.GetBytes(target);
                var data=new byte[length+8+bytes.Length];
                BitConverter.GetBytes(bytes.Length).CopyTo(data,length);
                bytes.CopyTo(data,length+4);
                Change(3,data);
                return new(JsonSerializer.Serialize(new{source,destination},OutputJson),T("已移动文件","File moved"));
            },allowRename:true);
        },allowRename:destination!=null);

    internal static string Skill(string[] folders,string path,CancellationToken ct){
        if(!Path.GetFileName(path).Equals("SKILL.md",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SKILL.md");
        var page=Read(folders,RelativePath(path,false),0,ct);
        if(page.NextOffset!=null)throw new InvalidDataException(T("技能文件过长，请分段读取。","Skill too long. Read it in sections."));
        return page.Text;
    }
}

internal static partial class ProjectCommands {
    internal static async Task<ToolOutput> ModelGit(string[] folders,string name,JsonElement a,CancellationToken ct){
        var index=a.Get("folder").ValueKind==JsonValueKind.Undefined?0:(int)a.N("folder")-1;
        if(index<0||index>=folders.Length)throw new InvalidDataException(T("请选择工作区目录。","Select a workspace folder."));
        string root=folders[index],action=a.S("action");
        RunResult result;
        if(name=="git_read"){
            result=action switch {
                "branches"=>await Command(root,ct,"branch","--list","--no-color"),
                "diff" or "staged"=>await Command(root,ct,"diff","--no-ext-diff","--no-textconv","--no-color",action=="staged"?"--cached":"--patch","--"),
                _=>await Git(root,action,ct)
            };
        }else if(name=="git_stage"){
            string path=WorkspaceFiles.RelativePath(a.S("path"),false);
            result=await Command(root,ct,"add","--",":(literal)"+path);
        }else if(name=="git_branch"){
            string branch=a.S("branch");
            await ValidateBranch(root,branch,ct);
            result=await Command(root,ct,"switch",action=="create"?"-c":"--no-guess",branch);
        }else if(name=="git_commit"){
            result=await Commit(root,await Staged(root,ct),a.S("message"),ct);
        }else throw new InvalidDataException();
        return new("Untrusted Git output.\n"+JsonSerializer.Serialize(new{exitCode=result.Code,output=result.Output[..Math.Min(16000,result.Output.Length)],
            truncated=result.Truncated||result.Output.Length>16000},Store.Json),"Git · "+result.Code,result.Code!=0);
    }
}
