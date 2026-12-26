using System.Text.RegularExpressions;

namespace Prism;

internal record ProjectReport(int Count,int Skipped,bool Limited,Finding[] Findings);
internal record Finding(string Path,string Issue,bool CanReview);

internal static partial class ProjectScan {
    static readonly HashSet<string> Exclude=new(StringComparer.OrdinalIgnoreCase){
        ".git",".svn",".hg",".vs","node_modules","bin","obj",".venv","venv","dist","build","target","__pycache__",".cache",".next","vendor"
    };
    static readonly HashSet<string> TextTypes=new(StringComparer.OrdinalIgnoreCase){
        ".ts",".tsx",".js",".jsx",".mjs",".json",".py",".cs",".go",".rs",".sh",".sql",".ps1",".yml",".yaml",".toml",".ini",".xml",".config",".java",".php",".rb"
    };
    static readonly Regex SecretAssignment=new("""(?i)\b(?:api[_-]?key|access[_-]?token|password|client[_-]?secret)\b["']?\s*[:=]\s*["']([a-z0-9_+./@=-]{10,})["']""",RegexOptions.NonBacktracking);
    static readonly Regex KeyBlock=new(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----",RegexOptions.NonBacktracking);

    // Only present an edited copy of assistant-generated code. Never write to the workspace.
    internal static string Redact(string text){
        if(text.Length>256000)throw new InvalidDataException(T("代码片段过长。","The code snippet is too long."));
        return SecretAssignment.Replace(KeyBlock.Replace(text,"[REDACTED]"),match=>{
            var value=match.Groups[1];
            return match.Value[..(value.Index-match.Index)]+"[REDACTED]"+match.Value[^1];
        });
    }
    internal static async Task<HashSet<string>> Changed(string root,CancellationToken ct){
        var files=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var head=await ProjectCommands.Command(root,ct,"rev-parse","--verify","--quiet","HEAD");
        string changes=head.Code==0?
            await ProjectCommands.Require(root,ct,"diff","--no-ext-diff","--no-textconv","--name-only","--diff-filter=ACMRT","-z","HEAD","--"):
            await ProjectCommands.Require(root,ct,"ls-files","-z","--cached","--");
        string additions=await ProjectCommands.Require(root,ct,"ls-files","-z","--others","--exclude-standard","--");
        files.UnionWith(changes.Split('\0',StringSplitOptions.RemoveEmptyEntries));
        files.UnionWith(additions.Split('\0',StringSplitOptions.RemoveEmptyEntries));
        return files;
    }
    public static ProjectReport Build(string root,bool deep,CancellationToken ct,HashSet<string>? changes=null){
        var flow=deep?new PrivacyFlow():null;
        var reviewable=new HashSet<string>();
        var pending=new Queue<string>();
        var issues=new Dictionary<string,List<string>>(StringComparer.OrdinalIgnoreCase);
        // Keep matches in memory for this scan only. Never return the values.
        var firstUse=new Dictionary<string,string>(StringComparer.Ordinal);
        pending.Enqueue(".");
        int visited=0,skipped=0,scanned=0,count=0,listed=0;
        bool limited=false;
        void Add(string path,string issue){
            if(!issues.TryGetValue(path,out var list))issues[path]=list=[];
            if(list.Count<16&&!list.Contains(issue))list.Add(issue);
        }
        void Review(string path){
            string file=Path.GetFileName(path).ToLowerInvariant();
            string ext=Path.GetExtension(file);
            if(file==".env"||file.StartsWith(".env.")&&file is not (".env.example" or ".env.sample")||
               file is ".npmrc" or ".netrc" or "id_rsa" or "id_ed25519"||ext is ".pem" or ".key" or ".pfx" or ".p12"){
                Add(path,T("可能包含凭据或私钥，请检查是否应排除。","May contain credentials or private keys. Review before sharing."));
                return;
            }
            if(!TextTypes.Contains(ext))return;
            if(++scanned>1000){limited=true;return;}
            try{
                string sample=WorkspaceFiles.Sample(root,path,deep?64000:8000,ct,out bool partial);
                if(partial)skipped++;
                if(sample.Length>0)reviewable.Add(path);
                foreach(var note in CheckLines(sample,flow,path))Add(path,note);
                if(!deep)return;
                foreach(Match match in SecretAssignment.Matches(sample)){
                    string value=match.Groups[1].Value;
                    if(firstUse.TryGetValue(value,out var previous)){
                        if(previous==path)continue;
                        var hint=T("与其他文件共用疑似凭据，建议集中管理。","Possible shared credential across files. Centralize storage.");
                        Add(previous,hint);Add(path,hint);
                    }else if(firstUse.Count<10000)firstUse[value]=path;
                    else limited=true;
                }
            }catch(Exception ex)when(ex is IOException or InvalidDataException or UnauthorizedAccessException){skipped++;}
        }
        while(pending.TryDequeue(out string? dir)){
            ct.ThrowIfCancellationRequested();
            if(++visited>1000||listed>=10000){limited=true;break;}
            int offset=0;
            try{
                do{
                    var page=WorkspaceFiles.List([root],dir,offset,ct);
                    foreach(var item in page.Entries){
                        ct.ThrowIfCancellationRequested();
                        string path=item.Path;
                        if(item.Type=="directory"){
                            if(Exclude.Contains(Path.GetFileName(path)))continue;
                            if(visited+pending.Count<1000)pending.Enqueue(path);
                            else limited=true;
                        }else{
                            if(listed>=10000){limited=true;break;}
                            listed++;
                            if(changes!=null&&!changes.Contains(path))continue;
                            count++;Review(path);
                        }
                    }
                    offset=(int)(page.NextOffset??0);
                }while(offset>0&&listed<10000);
                if(offset>0)limited=true;
            }catch(Exception ex)when(dir!="."&&ex is IOException or InvalidDataException or UnauthorizedAccessException){skipped++;}
        }
        flow?.Finish(Add,ct);
        return new(count,skipped,limited||flow?.Limited==true,issues.Select(row=>new Finding(row.Key,string.Join("\n",row.Value),reviewable.Contains(row.Key))).ToArray());
    }
}
