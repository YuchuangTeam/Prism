import {featureIcons} from "./Icons"
import {useState,useEffect,useSyncExternalStore} from "react"
import {Volume2,Square,Gauge,Play} from "lucide-react"
import {tr} from "./i18n"
import {rpc} from "./bridge"
import {reportError} from "./Dialog"
import {Choice} from "./Choice"
import {Field,Group,Switch,type Preferences} from "./Preferences"

type VoicePrefs=Pick<Preferences,"voice"|"voiceRate">
type Props={prefs:Preferences,set:(prefs:Partial<Preferences>)=>void}
let current="",timer=0
const listeners=new Set<()=>void>()
function subscribe(callback:()=>void){listeners.add(callback);return ()=>{listeners.delete(callback)}}
function setCurrent(id:string){
  window.clearTimeout(timer)
  current=id
  listeners.forEach(f=>f())
}
export async function speak(id:string,text:string,prefs:VoicePrefs){
  const stop=current===id
  setCurrent(stop?"":id)
  try{
    if(stop){await rpc("voiceStop");return}
    await rpc("voicePlay",{text,voice:prefs.voice,rate:prefs.voiceRate})
    const check=async()=>{
      if(current!==id)return
      const playing=await rpc<boolean>("voicePlaying").catch(()=>false)
      if(current!==id)return
      if(playing)timer=window.setTimeout(check,500)
      else setCurrent("")
    }
    if(current===id)timer=window.setTimeout(check,600)
  }catch(e){if(current===id)setCurrent("");reportError(e as Error)}
}
export function SpeechButton({id,text,prefs,preview=false}:{id:string,text:string,prefs:VoicePrefs,preview?:boolean}){
  const playing=useSyncExternalStore(subscribe,()=>current===id)
  useEffect(()=>()=>{
    if(current!==id)return
    setCurrent("")
    void rpc("voiceStop").catch(()=>{})
  },[id])
  const label=playing?tr("停止朗读"):preview?tr("试听"):tr("朗读回复")
  return <button className={preview?"plain":"glyph"} aria-label={label} title={label} onClick={()=>speak(id,text,prefs)}>
    {playing?<Square/>:preview?<Play/>:<Volume2/>}{preview&&label}
  </button>
}
export function VoicePanel({prefs,set}:Props){
  const [voices,update]=useState<string[]>([])
  useEffect(()=>{rpc<string[]>("voices").then(update).catch(reportError)},[])
  return <Group title={tr("语音朗读")}>
    <Field icon={featureIcons.voice} label={tr("声音")} info={tr("使用本机 Windows 语音包。")}>
      {voices.length?<Choice title={tr("声音")} value={voices.includes(prefs.voice)?prefs.voice:voices[0]}
        options={Object.fromEntries(voices.map(v=>[v,v]))} set={voice=>set({voice})}/>:<small>{tr("未找到语音包")}</small>}
    </Field>
    <Field icon={Gauge} label={tr("语速")}>
      <input aria-label={tr("语速")} type="range" min="-5" max="5" step="1" value={prefs.voiceRate} onChange={e=>set({voiceRate:e.target.valueAsNumber})}/>
      <span>{prefs.voiceRate}</span>
      <SpeechButton id="preview" text={tr("你好，这是 Prism 的语音朗读效果。")} prefs={prefs} preview/>
    </Field>
    <Field icon={Volume2} label={tr("自动朗读新回复")} info={tr("也可以点击回复下方的扬声器单独朗读。")}>
      <Switch label={tr("自动朗读新回复")} on={prefs.autoSpeak} set={autoSpeak=>set({autoSpeak})}/>
    </Field>
  </Group>
}
export function Experiments({prefs,set}:Props){
  return <Group title={tr("实验功能")}>
    <Field icon={featureIcons.experiments} label={tr("实时字数")} info={tr("在生成过程中显示回复正文的字符数，不包含思考和工具结果。")}>
      <Switch label={tr("实时字数")} on={prefs.liveCount} set={liveCount=>set({liveCount})}/>
    </Field>
  </Group>
}
