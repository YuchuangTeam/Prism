using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Prism;

internal static partial class WorkspaceFiles {
    [DllImport("Prism.Media.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    static extern int PrismSpeechWave(string path,string target);
    internal static void SpeechWave(string[] folders,string path,string target,CancellationToken ct){
        WithPath(folders,false,RelativePath(path,false),0,ct,file=>{
            using var handle=Open(file,false);
            var info=Media(file,path,default,false,ct).Output;
            var duration=JsonSerializer.Deserialize<JsonElement>(info[(info.IndexOf('\n')+1)..]).N("durationMs");
            if(duration>7200000)throw new InvalidDataException(T("请将音频拆成两小时以内的片段。","Split audio into clips of up to two hours."));
            File.WriteAllBytes(target,[]);
            if(PrismSpeechWave(file,target)!=0)throw new InvalidDataException(T("未能提取音轨，请检查文件格式。","Audio extraction failed. Check the media format."));
            return true;
        });
    }
}
internal static partial class LocalExecution {
    // SpeechRecognitionEngine is provided by Windows PowerShell's .NET Framework.
    // Only data crosses stdin. The script is fixed, never generated from media paths.
    const string Recognize="""
        $ErrorActionPreference='Stop'
        $ProgressPreference='SilentlyContinue'
        [Console]::InputEncoding=[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
        Add-Type -AssemblyName System.Speech
        $data=ConvertFrom-Json -InputObject ([Console]::In.ReadToEnd())
        $installed=[System.Speech.Recognition.SpeechRecognitionEngine]::InstalledRecognizers()
        $local=$installed | Where-Object { !$data.language -or $_.Culture.Name -eq $data.language -or $_.Culture.TwoLetterISOLanguageName -eq $data.language } | Select-Object -First 1
        if(!$local){exit 2}
        $engine=[System.Speech.Recognition.SpeechRecognitionEngine]::new($local)
        try{
            $engine.LoadGrammar([System.Speech.Recognition.DictationGrammar]::new())
            # Media Foundation writes WAVE_FORMAT_EXTENSIBLE. Skip the RIFF
            # chunks and specify the transcoder's PCM format directly.
            $audio=[IO.File]::OpenRead($data.target)
            $reader=[IO.BinaryReader]::new($audio)
            $audio.Position=12
            while($audio.Position+8 -le $audio.Length){
                $key=[Text.Encoding]::ASCII.GetString($reader.ReadBytes(4))
                $length=$reader.ReadUInt32()
                if($key -eq 'data'){break}
                $audio.Position+=$length+($length % 2)
            }
            if($key -ne 'data'){exit 3}
            $format=[System.Speech.AudioFormat.SpeechAudioFormatInfo]::new(16000,[System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen,[System.Speech.AudioFormat.AudioChannel]::Mono)
            $engine.SetInputToAudioStream($audio,$format)
            while($true){
                $phrase=$engine.Recognize([TimeSpan]::FromMinutes(5))
                if(!$phrase){break}
                [Console]::WriteLine($phrase.Text)
            }
        }finally{$engine.Dispose();if($reader){$reader.Dispose()}}
        """;
    internal static async Task<string> LocalSpeech(string[] folders,string path,string language,CancellationToken ct){
        var temp=Directory.CreateTempSubdirectory("PrismVoice-");
        string target=Path.Combine(temp.FullName,"speech.wav");
        try{
            await Task.Run(()=>WorkspaceFiles.SpeechWave(folders,path,target,ct),ct);
            string exe=Path.Combine(Environment.SystemDirectory,"WindowsPowerShell","v1.0","powershell.exe");
            var start=new ProcessStartInfo(exe){ArgumentList={"-NoProfile","-NonInteractive","-OutputFormat","Text","-EncodedCommand",Convert.ToBase64String(Encoding.Unicode.GetBytes(Recognize))}};
            var result=await Run(start,JsonSerializer.Serialize(new{language,target}),900,ct);
            if(result.Code==2)throw new InvalidDataException(T("未找到对应的 Windows 语音包，可在工具与授权中配置语音识别服务。","Install the Windows speech language pack or configure a speech service."));
            if(result.Code!=0)throw new InvalidDataException(T("本机语音识别失败，请检查 Windows 语音包。","Local transcription failed. Check the Windows speech language pack."));
            if(result.Truncated)throw new InvalidDataException(T("转写文本过长，请分段处理。","Transcript too long. Split the recording."));
            return result.Output;
        }finally{File.Delete(target);temp.Delete();}
    }
}
