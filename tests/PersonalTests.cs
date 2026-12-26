using Prism;
using System.IO;
using System.Text;
using System.Text.Json;

internal static class PersonalTests {
    public static void Verify(string root){
        var store=new Store(Path.Combine(root,"Personal"));
        var token=Guid.NewGuid().ToString();
        store.UpdatePersonal(JsonSerializer.SerializeToElement(new{section="memory",enabled=true,items=new[]{token}}));
        store.UpdatePersonal(JsonSerializer.SerializeToElement(new{section="instructions",enabled=true,text="Use short replies."}));
        var prompt=new Store(store.Root).Personal().Prompt();
        if(!prompt.Contains(token)||!prompt.Contains("Use short replies.")||
            Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(store.Root,"personal.bin"))).Contains(token))throw new Exception("Notes storage");
        store.UpdatePersonal(JsonSerializer.SerializeToElement(new{section="memory",enabled=false,items=new[]{token}}));
        if(store.Personal().Prompt().Contains(token))throw new Exception("Disabled memory");
        Console.WriteLine("OK encrypted preferences persist, disabled notes stay out of requests");
        var file=Path.Combine(root,"import.json");
        File.WriteAllText(file,"""
        [{"title":"First","id":"other","projectId":"untrusted","messages":[{"role":"system","text":"skip"},{"role":"user","content":"hello","files":[1]}]},
         {"title":"Second","current_node":"b","mapping":{"a":{"message":{"author":{"role":"user"},"content":{"parts":["first"]}}},"b":{"parent":"a","message":{"author":{"role":"assistant"},"content":{"parts":["reply"]}}}}}]
        """);
        var batch=ChatImport.Parse(file);
        if(batch.Length!=2||batch[1].Messages.Length!=2||batch[0].Messages.Single().Text!="hello")throw new Exception("Chat import");
        ChatImport.Save(store,batch);
        foreach(var entry in store.List()){
            var raw=store.Read(entry.Id);
            if(raw.S("projectId")!=""||raw.GetRawText().Contains("files")||entry.Id=="other")throw new Exception("Import retained unsafe metadata");
        }
        Console.WriteLine("OK ChatGPT and message-array imports only keep user/assistant text");
    }
}
