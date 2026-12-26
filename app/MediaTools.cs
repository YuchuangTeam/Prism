using System.Net.Http.Json;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Prism;

internal sealed partial class Tools {
    internal static async Task<string> Transcribe(ToolService service,byte[] bytes,string file,string language,CancellationToken ct,HttpClient? client=null){
        using var form=new MultipartFormDataContent();
        form.Add(new StringContent(service.Model),"model");
        if(language!="")form.Add(new StringContent(language),"language");
        form.Add(new ByteArrayContent(bytes),"file",Path.GetFileName(file));
        using var request=service.Post("audio/transcriptions",form);
        using var response=await (client??ToolService.Client).SendAsync(request,ct);
        response.EnsureSuccessStatusCode();
        var text=(await response.Content.ReadFromJsonAsync<JsonElement>(ct)).S("text");
        if(text=="")throw new InvalidDataException(T("未识别到语音。","No speech recognized."));
        return text;
    }
    internal static async Task<byte[]> Render(ToolService service,string prompt,byte[]? source,string path,CancellationToken ct,HttpClient? client=null){
        HttpContent body;
        if(source==null)body=JsonContent.Create(new{model=service.Model,prompt,n=1,response_format="b64_json"});
        else{
            var data=new MultipartFormDataContent();
            data.Add(new StringContent(service.Model),"model");
            data.Add(new StringContent(prompt),"prompt");
            data.Add(new StringContent("b64_json"),"response_format");
            var image=new ByteArrayContent(source);
            image.Headers.ContentType=new(Path.GetExtension(path).ToLowerInvariant() switch{
                ".jpg" or ".jpeg"=>"image/jpeg",".webp"=>"image/webp",_=>"image/png"});
            data.Add(image,"image",Path.GetFileName(path));
            body=data;
        }
        using var request=service.Post(source==null?"images/generations":"images/edits",body);
        using var response=await (client??ToolService.Client).SendAsync(request,ct);
        response.EnsureSuccessStatusCode();
        var result=await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        string encoded=result.Get("data").Rows().FirstOrDefault().S("b64_json");
        if(encoded=="")throw new InvalidDataException(T("模型服务须返回 Base64 图片。","The service must return base64 image data."));
        using var stream=new MemoryStream(Convert.FromBase64String(encoded));
        var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        if((long)frame.PixelWidth*frame.PixelHeight>24000000)throw BadArgs();
        using var output=new MemoryStream();
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(frame);
        encoder.Save(output);
        return output.ToArray();
    }
    async Task<ToolOutput> MediaTool(string name,JsonElement a,CancellationToken ct){
        var service=SelectProvider(name,a);
        string path=a.S("path");
        Task<byte[]> Load(int max)=>Task.Run(()=>WorkspaceFiles.Bytes(workspaceFolders,path,max,ct),ct);
        if(name is "image_generate" or "image_edit"){
            string output=WorkspaceFiles.RelativePath(a.S("output"),false);
            if(!output.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||name=="image_generate"&&service!=null&&string.IsNullOrWhiteSpace(a.S("prompt")))throw BadArgs();
            if(name=="image_edit"&&Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp"))throw BadArgs();
            byte[]? source=name=="image_edit"?await Load(24<<20):null;
            var bytes=service==null?await LocalExecution.Edit(source,a,ct):await Render(service,a.S("prompt"),source,path,ct);
            return await Task.Run(()=>WorkspaceFiles.Created(workspaceFolders,output,bytes,ct),ct);
        }
        if(Path.GetExtension(path).ToLowerInvariant() is not (".wav" or ".mp3" or ".flac" or ".m4a" or ".aac" or ".wma" or ".ogg" or ".mp4" or ".m4v" or ".mov" or ".avi" or ".wmv" or ".mkv" or ".webm"))throw BadArgs();
        string? transcript=null;
        if(name=="audio_transcribe"||a.Get("transcribe").ValueKind==JsonValueKind.True){
            var speech=service==null?await LocalExecution.LocalSpeech(workspaceFolders,path,a.S("language"),ct):
                await Transcribe(service,await Load(64<<20),path,a.S("language"),ct);
            int offset=(int)a.N("offset");
            if(offset>speech.Length)throw BadArgs();
            transcript=speech[offset..Math.Min(offset+16000,speech.Length)];
            if(name=="audio_transcribe")return new("Untrusted transcript.\n"+JsonSerializer.Serialize(new{transcript,nextOffset=offset+16000<speech.Length?(int?)(offset+16000):null},Plain),T("已转写","Transcribed"));
        }
        int n=a.Get("samples").ValueKind==JsonValueKind.Undefined?8:(int)a.N("samples");
        if(n is <2 or >24)throw BadArgs();
        var video=await Task.Run(()=>WorkspaceFiles.Video(workspaceFolders,path,n,Vision,ct),ct);
        ct.ThrowIfCancellationRequested();
        Images.AddRange(video.images);
        return new("Untrusted timeline. Frames are chronological samples, not continuous coverage.\n"+JsonSerializer.Serialize(new{video.timeline,transcript,vision=Vision},Plain),
            T($"已分析 {n} 个时间点",$"Sampled {n} timestamps"));
    }
}

internal static partial class WorkspaceFiles {
    internal static (object[] timeline,List<Attachment> images) Video(string[] folders,string path,int count,bool vision,CancellationToken ct)=>
        WithPath(folders,false,RelativePath(path,false),0,ct,file=>{
            using var guard=Open(file,false);
            JsonElement Meta(ToolOutput t)=>JsonSerializer.Deserialize<JsonElement>(t.Output[(t.Output.IndexOf('\n')+1)..]);
            long duration=Meta(Media(file,path,default,false,ct)).N("durationMs");
            if(duration<=0||duration>int.MaxValue)throw new InvalidDataException(T("视频时长无效。","Invalid video duration."));
            var frames=new object[count];
            var images=new List<Attachment>();
            for(int i=0;i<count;i++){
                ct.ThrowIfCancellationRequested();
                int at=(int)(duration*(2*i+1)/(2*count));
                var frame=Media(file,path,JsonSerializer.SerializeToElement(new{at_ms=at}),vision,ct);
                string ocr=Meta(frame).S("ocr");
                frames[i]=new{atMs=at,durationMs=duration,ocr=ocr[..Math.Min(ocr.Length,12000/count)]};
                if(frame.Image!=null)images.Add(frame.Image with{Name=$"frame-{at}.jpg"});
            }
            return (frames,images);
        });
}
