using System.Text.Json;

namespace Prism;

// Windows SAPI uses the voices installed for the current desktop user.
internal sealed class Speech {
    dynamic? speaker;
    dynamic Voice=>speaker??=Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice",true)!)!;
    public string[] Voices(){
        dynamic voices=Voice.GetVoices();
        var result=new List<string>();
        for(int i=0;i<voices.Count;i++)result.Add((string)voices.Item(i).GetDescription());
        return result.ToArray();
    }
    public void Play(JsonElement p){
        var text=p.S("text");
        if(text.Length==0||text.Length>100_000)throw new InvalidDataException(T("请选择 10 万字符以内的文本。","Choose text up to 100,000 characters."));
        dynamic tokens=Voice.GetVoices();
        int index=Array.IndexOf(Voices(),p.S("voice"));
        if(tokens.Count==0)throw new InvalidOperationException(T("未找到 Windows 语音包。","No Windows voices found."));
        Voice.Voice=tokens.Item(Math.Max(0,index));
        Voice.Rate=(int)Math.Clamp(p.N("rate"),-5,5);
        // Asynchronous, purge any older request, treat markup as plain text.
        Voice.Speak(text,1|2|16);
    }
    public bool Playing=>speaker is not null&&Voice.Status.RunningState==2;
    public void Stop(){if(speaker is not null)Voice.Speak("",1|2|16);}
}
