using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Prism;

internal static class ProjectTests {
    static void Check(bool test,string name){
        if(!test)throw new Exception(name);
        Console.WriteLine("OK "+name);
    }
    public static async Task Verify(string root){
        var ct=CancellationToken.None;
        string dir=Directory.CreateDirectory(Path.Combine(root,"Test repo 测试")).FullName;
        File.WriteAllText(Path.Combine(dir,"README.md"),"hello");
        const string fixture="synthetic_sample_01";
        File.WriteAllText(Path.Combine(dir,"example.py"),$"password = \"{fixture}\"");
        File.WriteAllText(Path.Combine(dir,".env"),"fixture");
        Directory.CreateDirectory(Path.Combine(dir,"node_modules"));
        File.WriteAllText(Path.Combine(dir,"node_modules","skip.js"),"fixture");
        var report=ProjectScan.Build(dir,false,ct);
        Check(report.Count==3,"local checks skip dependency folders");
        Check(report.Findings.Length==2&&!JsonSerializer.Serialize(report).Contains(fixture),"local checks report paths without credential values");
        var pages=Directory.CreateDirectory(Path.Combine(root,"Paged checks")).FullName;
        for(int i=0;i<175;i++)File.WriteAllText(Path.Combine(pages,$"item-{i}.md"),"sample");
        var many=ProjectScan.Build(pages,false,ct);
        Check(!many.Limited&&many.Count==175,"security checks include subsequent directory pages");
        File.WriteAllText(Path.Combine(dir,"other.js"),new string(' ',8100)+$"const apiKey = \"{fixture}\"");
        var deep=ProjectScan.Build(dir,true,ct);
        Check(deep.Findings.Length==3&&deep.Findings.Count(f=>f.Issue.Contains("共用")||f.Issue.Contains("shared"))==2&&
          !JsonSerializer.Serialize(deep).Contains(fixture),"deep review correlates repeated credentials beyond the first page without returning values");
        Check(ProjectScan.Redact($"password = \"{fixture}\"")=="password = \"[REDACTED]\""&&
          ProjectScan.Redact("let x = 7")=="let x = 7","sanitize generated credential assignments without changing ordinary snippets");
        var linked=Directory.CreateDirectory(Path.Combine(root,"Privacy flow")).FullName;
        File.WriteAllText(Path.Combine(linked,"a.js"),"function privateValue() { return account.accessToken; }");
        File.WriteAllText(Path.Combine(linked,"b.js"),"function forwardedValue() { return privateValue(); }");
        File.WriteAllText(Path.Combine(linked,"c.js"),"console.log(forwardedValue());");
        var cross=ProjectScan.Build(linked,true,ct);
        Check(cross.Findings.Single().Path=="c.js"&&cross.Findings.Single().Issue.Contains("a.js#1")&&cross.Findings.Single().Issue.Contains("b.js#1"),
              "deep review links sensitive values through function returns in separate files");
        var clean=ProjectScan.CheckGenerated("console.log(password);");
        Check(clean.Repaired&&!clean.Text.Contains("password")&&clean.Notes.Length==1,"generated log statements get a redacted copy");
        var preview=ProjectScan.ReviewFile(dir,"example.py",ct);
        Check(preview.Repaired&&!preview.Text.Contains(fixture)&&File.ReadAllText(Path.Combine(dir,"example.py")).Contains(fixture),
            "repair preview never writes to source files");
        var git=ProjectCommands.GitExecutable();
        async Task Setup(params string[] args){
            var start=new ProcessStartInfo(git){WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true};
            foreach(string arg in args)start.ArgumentList.Add(arg);
            using var child=Process.Start(start)!;
            await child.WaitForExitAsync();
            Check(child.ExitCode==0,"fixture git "+args[^1]);
        }
        await Setup("init","-q");
        await Setup("add","README.md");
        await Setup("-c","user.name=Prism Test","-c","user.email=test@example.invalid","-c","commit.gpgsign=false","commit","-q","-m","fixture");
        Check((await ProjectCommands.Git(dir,"status",ct)).Output.Contains("example.py"),"git status in selected project");
        Check((await ProjectCommands.Git(dir,"history",ct)).Output.Contains("fixture"),"git history");
        var statusTool=await ProjectCommands.ModelGit([dir],"git_read",JsonSerializer.SerializeToElement(new{action="status"}),ct);
        Check(!statusTool.Failed&&statusTool.Output.Contains("example.py"),"Git model tool reads the selected repository");
        var changes=await ProjectScan.Changed(dir,ct);
        Check(!changes.Contains("README.md")&&changes.Contains("other.js")&&ProjectScan.Build(dir,false,ct,changes).Count==3,"light review covers untracked files and skips unchanged files");
        var store=new Store(Path.Combine(root,"Tree storage"));
        var add=await store.AddTree(dir,root,false,true,1,ct);
        var old=store.ManagedTrees().Single();
        Check(add.Code==0&&File.Exists(Path.Combine(old.Folder,"README.md")),"register new managed checkout");
        Check((await ProjectCommands.Git(dir,"trees",ct)).Output.Contains(Path.GetFileName(old.Folder)),"list existing worktrees");
        File.WriteAllText(Path.Combine(old.Folder,"untracked.txt"),"local edits");
        await store.AddTree(dir,root,false,true,1,ct);
        Check(store.ManagedTrees().All(t=>t.Backup==null)&&Directory.Exists(old.Folder),"keep dirty worktrees even over the limit");
        File.Delete(Path.Combine(old.Folder,"untracked.txt"));
        await store.AddTree(dir,root,false,true,2,ct);
        Check(!Directory.Exists(old.Folder)&&new Store(store.Root).ManagedTrees().Single(t=>t.Id==old.Id).Backup!=null,
            "automatic cleanup backs up the oldest clean managed checkout");
        var restored=await store.RestoreTree(dir,old.Id,ct);
        Check(restored.Code==0&&File.Exists(Path.Combine(old.Folder,"README.md")),"restore checkout from Git backup");
        await store.AddTree(dir,root,false,false,1,ct);
        Check(store.ManagedTrees().Count(t=>t.Backup==null)==4,"disabling cleanup leaves all worktrees untouched");
        var branch=await ProjectCommands.CreateBranch(dir,"prism/demo",ct);
        Check(branch.Code==0,"create and switch to a prefixed branch");
        try{await ProjectCommands.CreateBranch(dir,"--detach",ct);throw new Exception("Invalid branch accepted");}
        catch(InvalidDataException){Console.WriteLine("OK reject invalid branch names");}
        File.AppendAllText(Path.Combine(dir,"README.md")," private fixture");
        await Setup("add","README.md");
        var stats=await ProjectCommands.CommitStats(dir,ct);
        Check(stats.Contains("README.md")&&!stats.Contains("private fixture"),"only staged stats are used for commit suggestions");
        await Setup("config","user.email","test@example.invalid");
        await Setup("config","user.name","Prism Test");
        await Setup("config","commit.gpgsign","false");
        var approved=await ProjectCommands.Staged(dir,ct);
        Check((await ProjectCommands.Commit(dir,approved,"fixture message",ct)).Code==0&&
            (await ProjectCommands.Require(dir,ct,"log","-1","--format=%s"))=="fixture message","commit confirmed staged changes only");
        var bare=Path.Combine(root,"test remote.git");
        await Setup("init","--bare","-q",bare);
        await Setup("remote","add","origin",bare);
        var plan=await ProjectCommands.PreviewPush(dir,false,ct);
        Check(plan.Lease==null&&plan.Destination=="refs/heads/prism/demo"&&(await ProjectCommands.Push(dir,plan,ct)).Code==0,
            "normal push to an isolated local bare repository");
        var force=await ProjectCommands.PreviewPush(dir,true,ct);
        Check(force.Lease==plan.Head,"force-with-lease pins the reviewed remote tracking ref");
        await Setup("--git-dir="+bare,"update-ref","-d",force.Destination);
        Check((await ProjectCommands.Push(dir,force,ct)).Code!=0,"lease refuses stale updates");
        await store.AddTree(dir,root,true,false,15,ct);
        Check(store.ManagedTrees().Count==5,"fetch before adding a checkout from a local upstream");
        await Setup("worktree","lock",old.Folder);
        try{await store.RemoveTree(dir,old.Id,ct);throw new Exception("locked checkout removed");}
        catch(InvalidOperationException){Check(Directory.Exists(old.Folder),"manual cleanup respects locks");}
        await Setup("worktree","unlock",old.Folder);
        Check((await store.RemoveTree(dir,old.Id,ct)).Output.StartsWith("refs/prism/")&&!Directory.Exists(old.Folder),
            "confirmed removal leaves a restorable backup");
    }
}
