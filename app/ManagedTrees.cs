using System.Security.Cryptography;
using System.Text.Json;

namespace Prism;

internal record ManagedTree(string Id,string Repository,string Folder,string GitDir,DateTimeOffset Created,string? Backup=null);

internal sealed partial class Store {
    string TreesFile=>Path.Combine(Root,"worktrees.bin");
    internal List<ManagedTree> ManagedTrees(){
        if(!File.Exists(TreesFile))return [];
        var clear=Unprotect(File.ReadAllBytes(TreesFile));
        try{return JsonSerializer.Deserialize<List<ManagedTree>>(clear,Json)??[];}
        finally{CryptographicOperations.ZeroMemory(clear);}
    }
    void SaveTrees(List<ManagedTree> rows)=>Write(TreesFile,Protect(JsonSerializer.SerializeToUtf8Bytes(rows,Json)));
    static bool Same(string a,string b)=>string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),StringComparison.OrdinalIgnoreCase);

    async Task<bool> Retire(ManagedTree tree,List<ManagedTree> rows,CancellationToken ct){
        string path=tree.Folder;
        // Only consider Prism-created, detached checkouts which still refer to the registered Git directory.
        if(!Directory.Exists(path)||File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)||
            !File.Exists(Path.Combine(path,".git"))||!Directory.Exists(tree.GitDir)||
            File.Exists(Path.Combine(tree.GitDir,"locked")))return false;
        foreach(var project in Config.Projects.Values)
            foreach(var folder in project.Details?.Folders??[]){
                if(Same(folder,path)||Path.GetFullPath(folder).StartsWith(path+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))return false;
            }
        var admin=await ProjectCommands.Require(path,ct,"rev-parse","--absolute-git-dir");
        if(!Same(admin,tree.GitDir))return false;
        var detached=await ProjectCommands.Command(path,ct,"symbolic-ref","-q","HEAD");
        if(detached.Code!=1)return false;
        var state=await ProjectCommands.Command(path,ct,"status","--porcelain=v1","--ignored","--untracked-files=all","--ignore-submodules=none");
        if(state.Code!=0||state.Truncated||state.Output.Length>0)return false;
        var head=await ProjectCommands.Require(path,ct,"rev-parse","--verify","HEAD");
        string backup="refs/prism/worktree-backups/"+tree.Id;
        await ProjectCommands.Require(tree.Repository,ct,"update-ref","--create-reflog",backup,head);
        if(await ProjectCommands.Require(path,ct,"rev-parse","HEAD")!=head)return false;
        // Never force removal. Git also checks locks and changes at the time of removal.
        var removed=await ProjectCommands.Command(tree.Repository,ct,"worktree","remove","--",path);
        if(removed.Code!=0)return false;
        rows[rows.IndexOf(tree)]=tree with {Backup=backup};
        SaveTrees(rows);
        return true;
    }

    public async Task<RunResult> AddTree(string root,string parent,bool fetch,bool cleanup,int limit,CancellationToken ct){
        if(limit is <1 or >100||!Path.IsPathFullyQualified(parent)||!Directory.Exists(parent))throw new ArgumentException();
        var rows=ManagedTrees();
        string id=Guid.NewGuid().ToString("N"),target=Path.Combine(parent,"Prism-"+id[..10]);
        if(Path.Exists(target))throw new IOException(T("目标文件夹已存在。","The destination already exists."));
        if(fetch)await ProjectCommands.Require(root,ct,"fetch","--no-recurse-submodules");
        var result=await ProjectCommands.Command(root,ct,"worktree","add","--detach","--",target,"HEAD");
        if(result.Code!=0)return result;
        string admin=await ProjectCommands.Require(target,CancellationToken.None,"rev-parse","--absolute-git-dir");
        var created=new ManagedTree(id,root,target,admin,DateTimeOffset.UtcNow);
        rows.Add(created);
        SaveTrees(rows);
        if(!cleanup)return result with {Output=target};
        var existing=rows.Where(r=>r.Id!=id&&r.Backup==null&&Same(r.Repository,root)&&Directory.Exists(r.Folder))
            .OrderBy(r=>r.Created).ToList();
        int remove=existing.Count+1-limit,retired=0;
        foreach(var row in existing){
            if(retired>=remove)break;
            ct.ThrowIfCancellationRequested();
            try{if(await Retire(row,rows,ct))retired++;}
            catch(Exception e)when(e is InvalidOperationException or IOException or UnauthorizedAccessException){
                // An inaccessible tree must never force deletion or invalidate a successful creation.
            }
        }
        string note=retired>0?T($"\n已备份并清理 {retired} 个旧工作树。",$"\nBacked up and removed {retired} old worktrees."):"";
        if(retired<remove)note+=T("\n部分工作树需保留，数量仍超过限制。","\nSome worktrees were protected. The count is still over the limit.");
        return result with {Output=target+note};
    }

    internal object[] TreeView()=>ManagedTrees().Select(tree=>(object)new{
        tree.Id,tree.Repository,tree.Folder,tree.Created,tree.Backup,
        available=Directory.Exists(tree.GitDir)&&File.Exists(Path.Combine(tree.Folder,".git"))
    }).ToArray();
    public void OpenTree(string id){
        var tree=ManagedTrees().Single(t=>t.Id==id&&t.Backup==null);
        if(!File.Exists(Path.Combine(tree.Folder,".git")))throw new DirectoryNotFoundException();
        var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"));
        start.ArgumentList.Add(tree.Folder);
        System.Diagnostics.Process.Start(start);
    }
    public async Task<RunResult> RemoveTree(string root,string id,CancellationToken ct){
        var rows=ManagedTrees();
        var tree=rows.Single(t=>t.Id==id&&t.Backup==null&&Same(root,t.Repository));
        if(!await Retire(tree,rows,ct))throw new InvalidOperationException(T("无法安全移除。请检查工作树是否有改动、已锁定或仍被使用。",
            "Could not remove this worktree safely. Check local changes, locks and active workspaces."));
        return new(0,rows.Single(t=>t.Id==id).Backup!,false);
    }
    public async Task<RunResult> RestoreTree(string root,string id,CancellationToken ct){
        var rows=ManagedTrees();
        int i=rows.FindIndex(row=>row.Id==id&&row.Backup!=null&&Same(root,row.Repository));
        if(i<0)throw new InvalidDataException();
        var tree=rows[i];
        if(Path.Exists(tree.Folder))throw new IOException(T("原路径已被占用。","The original path is already in use."));
        var result=await ProjectCommands.Command(root,ct,"worktree","add","--detach","--",tree.Folder,tree.Backup!);
        if(result.Code!=0)return result;
        var admin=await ProjectCommands.Require(tree.Folder,CancellationToken.None,"rev-parse","--absolute-git-dir");
        rows[i]=tree with {Backup=null,GitDir=admin,Created=DateTimeOffset.UtcNow};
        SaveTrees(rows);
        return result with {Output=tree.Folder};
    }
}
