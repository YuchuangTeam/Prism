using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;

namespace Prism;

internal record BrowserOptions(bool RecordHistory=true,string DownloadFolder="",bool AskDownload=false);
internal record BrowserRecord(string Id,string Name,string Location,DateTimeOffset Time);

internal sealed partial class Store {
    string BrowserFile(bool downloads)=>Path.Combine(Root,downloads?"downloads.bin":"visits.bin");
    void WriteBrowser(bool downloads,BrowserRecord[] rows){
        string file=BrowserFile(downloads);
        if(rows.Length==0)File.Delete(file);
        else Write(file,Protect(JsonSerializer.SerializeToUtf8Bytes(rows,Json)));
    }
    internal BrowserRecord[] BrowserRecords(bool downloads){
        string file=BrowserFile(downloads);
        if(!File.Exists(file))return [];
        var bytes=Unprotect(File.ReadAllBytes(file));
        try{
            var rows=JsonSerializer.Deserialize<BrowserRecord[]>(bytes,Json)??[];
            if(downloads)return rows;
            var since=DateTimeOffset.UtcNow.AddDays(-90);
            var kept=rows.Where(row=>row.Time>=since).ToArray();
            if(kept.Length!=rows.Length)WriteBrowser(false,kept);
            return kept;
        }finally{CryptographicOperations.ZeroMemory(bytes);}
    }
    internal void RecordBrowser(bool downloads,string name,string location,DateTimeOffset? time=null){
        if(!downloads&&(!Config.Browser.RecordHistory||!BrowserWindow.WebAddress(location,out _)||location.Length>8192))return;
        if(downloads&&!Path.IsPathFullyQualified(location))return;
        if(string.IsNullOrWhiteSpace(name))name=location;
        var entry=new BrowserRecord(Guid.NewGuid().ToString("N"),name[..Math.Min(name.Length,512)],location,time??DateTimeOffset.UtcNow);
        var rows=BrowserRecords(downloads);
        WriteBrowser(downloads,[entry,..rows.Take(1999)]);
    }
    internal BrowserRecord[] RemoveBrowser(bool downloads,string id){
        if(id=="*"){WriteBrowser(downloads,[]);return [];}
        var kept=BrowserRecords(downloads).Where(r=>r.Id!=id).ToArray();
        WriteBrowser(downloads,kept);
        return kept;
    }
    public void ShowDownload(string id){
        var item=BrowserRecords(true).Single(r=>r.Id==id);
        string? folder=Path.GetDirectoryName(item.Location);
        if(!Directory.Exists(folder))throw new DirectoryNotFoundException(T("找不到下载目录。","Download folder not found."));
        var start=new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"));
        start.ArgumentList.Add(folder);
        Process.Start(start);
    }
    public void BrowserPreference(string key,bool value){
        Change(s=>{
            switch(key){
                case "builtInBrowser":s.BuiltInBrowser=value;break;
                case "recordHistory":s.Browser=s.Browser with {RecordHistory=value};break;
                case "askDownload":s.Browser=s.Browser with {AskDownload=value};break;
                default:throw new ArgumentException();
            }
        });
    }
    public void PickDownloads(Window owner,bool reset){
        string folder="";
        if(!reset){
            var picker=new OpenFolderDialog{Title=T("选择下载位置","Select a download folder"),AddToRecent=false};
            if(Directory.Exists(Config.Browser.DownloadFolder))picker.InitialDirectory=Config.Browser.DownloadFolder;
            if(picker.ShowDialog(owner)!=true)return;
            folder=picker.FolderName;
        }
        Change(s=>s.Browser=s.Browser with {DownloadFolder=folder});
    }
}
