using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Linq;

namespace Prism;

internal sealed record Attachment(string Name,string Text,string? Jpeg=null,bool Ocr=false){
    const int MaxText=500_000;
    [DllImport("Prism.Media.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern int PrismRead(string? pdf,byte[]? image,int length,[Out]char[] output,int limit);
    static string Extract(string? pdf,byte[]? image,out int status){
        var chars=new char[MaxText+1];
        status=PrismRead(pdf,image,image?.Length??0,chars,chars.Length);
        if(status==-2)throw TooLarge();
        if(status==-3)throw new InvalidDataException(T("扫描版 PDF 请分成每份 24 页以内。","Split scanned PDFs into at most 24 pages each."));
        if(status<0&&pdf!=null)throw new InvalidDataException(T("无法读取此 PDF，请检查文件或密码。","Could not read this PDF. Check the file or password."));
        return status<0?"":new string(chars).TrimEnd('\0').Trim();
    }
    static Exception TooLarge()=>new InvalidDataException(T("文件较大，请分段添加。","File too large. Split it before attaching."));
    public static Attachment Read(string path){
        var f=new FileInfo(path);
        if(!f.Exists||f.Length==0)throw new InvalidDataException(T("文件不存在或为空。","File is missing or empty."));
        if(f.Length>64L<<20)throw TooLarge();
        string ext=f.Extension.ToLowerInvariant(),text;
        bool ocr=false;
        if(ext is ".pdf"){
            text=Extract(f.FullName,null,out int method);ocr=method==2;
        }else if(ext is ".docx" or ".pptx" or ".xlsx")text=Office(f.FullName,ext);
        else if(ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff" or ".webp"){
            using var stream=f.OpenRead();
            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.OnDemand);
            return FromImage(f.Name,frame);
        }else{
            if(f.Length>MaxText*4)throw TooLarge();
            var bytes=File.ReadAllBytes(f.FullName);
            try{using var reader=new StreamReader(new MemoryStream(bytes),new UTF8Encoding(false,true),true);text=reader.ReadToEnd();}
            catch(DecoderFallbackException){
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                text=Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback).GetString(bytes);
            }
            if(text.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t' or '\f')))
                throw new InvalidDataException(T("请选择纯文本、Office 文档、PDF 或图片。","Choose a text file, Office document, PDF or image."));
        }
        if(text.Length>MaxText)throw TooLarge();
        if(string.IsNullOrWhiteSpace(text))throw new InvalidDataException(T("未能提取可读文字。","No readable text extracted."));
        return new(f.Name,text,null,ocr);
    }
    static string Office(string path,string ext){
        using var zip=ZipFile.OpenRead(path);
        long remaining=24L<<20;
        XDocument Load(ZipArchiveEntry entry){
            if((remaining-=entry.Length)<0)throw TooLarge();
            using var s=entry.Open();
            using var reader=XmlReader.Create(s,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=24L<<20});
            return XDocument.Load(reader);
        }
        var result=new StringBuilder();
        string[] shared=ext==".xlsx"&&zip.GetEntry("xl/sharedStrings.xml") is {} table?
            Load(table).Descendants().Where(n=>n.Name.LocalName=="si").Select(n=>n.Value).ToArray():[];
        string prefix=ext switch{".docx"=>"word/document.xml",".pptx"=>"ppt/slides/slide",_=>"xl/worksheets/sheet"};
        foreach(var part in zip.Entries.Where(e=>e.FullName.StartsWith(prefix,StringComparison.Ordinal)&&e.FullName.EndsWith(".xml")).OrderBy(e=>e.Name.Length).ThenBy(e=>e.Name)){
            var doc=Load(part);
            if(ext==".xlsx"){
                result.AppendLine(part.Name);
                foreach(var row in doc.Descendants().Where(x=>x.Name.LocalName=="row")){
                    foreach(var cell in row.Elements().Where(x=>x.Name.LocalName=="c")){
                        string v=cell.Elements().FirstOrDefault(x=>x.Name.LocalName is "v" or "is")?.Value??"";
                        if((string?)cell.Attribute("t")=="s"&&int.TryParse(v,out int i)&&i>=0&&i<shared.Length)v=shared[i];
                        result.Append(cell.Attribute("r")?.Value).Append('=').Append(v).Append('\t');
                        if(result.Length>MaxText)throw TooLarge();
                    }
                    result.AppendLine();
                }
            }else{
                foreach(var n in doc.Descendants()){
                    if(n.Name.LocalName=="p")result.AppendLine();
                    else if(n.Name.LocalName is "br" or "tab")result.Append(' ');
                    else if(n.Name.LocalName=="t")result.Append(n.Value);
                    if(result.Length>MaxText)throw TooLarge();
                }
            }
        }
        return result.ToString().Trim();
    }
    public static Attachment FromImage(string name,BitmapSource bitmap){
        int w=bitmap.PixelWidth,h=bitmap.PixelHeight;
        if((long)w*h>80_000_000||w<1||h<1)throw TooLarge();
        double scale=Math.Min(1,2048.0/Math.Max(w,h));
        w=Math.Max(1,(int)(w*scale));h=Math.Max(1,(int)(h*scale));
        var image=new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        using(var canvas=image.RenderOpen()){
            var rect=new Rect(0,0,w,h);
            canvas.DrawRectangle(Brushes.White,null,rect);canvas.DrawImage(bitmap,rect);
        }
        var res=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);res.Render(image);
        var encoder=new JpegBitmapEncoder{QualityLevel=92};
        encoder.Frames.Add(BitmapFrame.Create(res));
        using var buffer=new MemoryStream();encoder.Save(buffer);
        var bytes=buffer.ToArray();
        var text=Extract(null,bytes,out _);
        return new(name,text,Convert.ToBase64String(bytes),true);
    }
}
