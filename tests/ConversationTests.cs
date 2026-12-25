using Prism;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class ConversationTests {
    static void Check(bool ok,string note){
        if(!ok)throw new Exception(note);
        Console.WriteLine("OK "+note);
    }
    public static async Task Verify(string fixture){
        var root=Path.Combine(fixture,"ChatPrivacy");
        var source=Directory.CreateDirectory(Path.Combine(fixture,"ProjectSource")).FullName;
        var original=Path.Combine(source,"notes.txt");
        File.WriteAllText(original,"do not touch");
        var store=new Store(root);
        string Id()=>Guid.NewGuid().ToString();
        var project=Id();var first=Id();var second=Id();var keep=Id();var third=Id();
        var token=Guid.NewGuid().ToString("N");
        string PathFor(string id)=>Path.Combine(root,"Chats",id+".json");
        JsonElement Sample(string id,string projectId,string text)=>JsonSerializer.SerializeToElement(new{
            id,projectId,title=text,summary=new{count=2,text},queue=new[]{new {text}},
            messages=new object[]{new {role="user",text,files=new[]{new{name=original,text}}},
                new {role="assistant",text,parts=new object[]{new{reason=text},new{kind="tool",result=text}}}}
        });
        bool Contains(string needle)=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
            .Any(p=>p.Contains(needle)||Encoding.UTF8.GetString(File.ReadAllBytes(p)).Contains(needle));
        store.Organize("project",project,"create","Privacy",new("folder","blue",[source]));
        store.Save(Sample(keep,"","unrelated"));
        store.Save(Sample(first,project,token));
        store.Organize("chat",first,"rename",token);
        store.Change(s=>{s.SetAccess(first,"ask");s.SetRule(first,"web_fetch","deny");});
        Check(!Contains(token)&&File.GetAttributes(PathFor(first)).HasFlag(FileAttributes.NotContentIndexed),"chat and title protected before persistence, content indexing excluded");
        store=new Store(root);
        Check(store.Read(first).S("title")==token&&store.Config.Labels[first].Name==token,"protected chats and titles survive restart");
        File.WriteAllText(PathFor(second),Sample(second,project,token).GetRawText());
        Check(store.Read(second).S("title")==token,"legacy chats remain readable");
        store.Organize("project",project,"archive");
        bool stale=false;
        try{store.UpdateArchive(project,[first],true,"delete");}catch(InvalidOperationException){stale=true;}
        Check(stale&&store.List().Count==3,"incomplete or stale group confirmation cannot delete chats");
        store.UpdateArchive(project,[first],false,"restore");
        Check(!store.Config.Projects[project].Archived&&!store.Config.Labels[first].Archived&&store.Config.Labels[second].Archived,"single unarchive keeps sibling hidden");
        File.WriteAllText(PathFor(second)+".tmp",token);
        store.UpdateArchive(project,[second],true,"delete");
        Check(!File.Exists(PathFor(second))&&!File.Exists(PathFor(second)+".tmp")&&File.Exists(PathFor(first))&&store.Config.Projects.ContainsKey(project),"active group deletion targets only archived children and temporary files");
        store.Save(Sample(third,project,token));
        store.Organize("project",project,"archive");
        store.UpdateArchive(project,[first,third],true,"restore");
        Check(!store.Config.Projects[project].Archived,"restore entire workspace");
        store.Organize("project",project,"archive");
        store.TrackInstance(first,"one");
        store.TrackInstance(third,"one");
        store.TrackInstance(keep,"two");
        try{await store.ReleaseCaches([first],_=>throw new IOException("busy"));}catch(IOException){}
        var released=new List<string>();
        await store.ReleaseCaches([first,third],instance=>{released.Add(instance);return Task.CompletedTask;});
        Check(released.SequenceEqual(["one"]),"release only touched engine, retry failed release, deduplicate shared cache");
        store.UpdateArchive(project,[first,third],true,"delete");
        store=new Store(root);
        Check(!Contains(token)&&!Contains(project)&&!Contains(first)&&!Contains(second)&&!Contains(third)
            &&store.Config.Projects.Count==0&&store.Config.Overrides.Count==0&&store.Config.Access.Count==0&&store.Config.Labels.Count==0
            &&store.List().Single().Id==keep&&File.ReadAllText(original)=="do not touch","whole workspace deletion leaves no chat records or metadata and preserves sources and unrelated chats");
        File.WriteAllText(PathFor(first),Sample(first,"",token).GetRawText());
        store.Delete(first);
        Check(!Contains(token)&&!Contains(first),"single permanent deletion clears legacy data");
        store.Save(Sample(first,"",token));
        store.Organize("chat",first,"rename",token);
        File.WriteAllText(PathFor(first)+".tmp",token);
        File.WriteAllText(PathFor(third)+".tmp",token);
        File.WriteAllText(Path.Combine(root,"settings.json.tmp"),token);
        File.WriteAllText(Path.Combine(root,"delete-pending.json"),JsonSerializer.Serialize(new{ids=new[]{first}}));
        store=new Store(root);
        Check(!Contains(token)&&!Contains(first)&&!Contains(third)&&store.Config.Labels.Count==0&&store.List().Single().Id==keep,"startup completes interrupted deletion and purges orphaned snapshots");
    }
}
