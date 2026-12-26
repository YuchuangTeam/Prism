import {useRef,useState,type KeyboardEvent,type RefObject} from "react"
import {Check,Mic,Pencil,Square,SquareCheck,X} from "lucide-react"
import {tr} from "./i18n"
import {featureIcons} from "./Icons"
import {rpc,type Question} from "./bridge"
import {reportError} from "./Dialog"

export function VoiceInput({input}:{input:RefObject<HTMLTextAreaElement|null>}){
  return <button className="glyph dictate" aria-label={tr("语音输入")} title={tr("语音输入 (Win + H)")} onClick={()=>{
    input.current?.focus()
    void rpc("dictate").catch(reportError)
  }}><Mic/></button>
}

export function QuestionCard({question,answer,close,disabled}:{
  question:Question,answer:(text:string)=>void,close:()=>void,disabled:boolean
}){
  const [selected,select]=useState<number[]>([]),[text,type]=useState("")
  const input=useRef<HTMLTextAreaElement>(null)
  const multiple=question.multiple&&question.options.length>1
  const choices=question.options.filter((_,i)=>selected.includes(i))
  const selection=choices.length>1?choices.map(label=>"- "+label).join("\n"):choices[0]
  const reply=[selection,text.trim()].filter(Boolean).join("\n\n")
  function send(){if(reply&&!disabled)answer(reply)}
  function choose(index:number){
    select(previous=>previous.includes(index)?previous.filter(i=>i!==index):multiple?[...previous,index]:[index])
    if(multiple)return
    type("")
    if(input.current)input.current.style.height="auto"
  }
  function navigate(e:KeyboardEvent<HTMLElement>){
    if(e.nativeEvent.isComposing||e.shiftKey||e.ctrlKey||e.altKey||e.metaKey)return
    if(e.key==="Escape"){e.stopPropagation();e.preventDefault();close();return}
    const buttons=e.currentTarget.querySelectorAll<HTMLButtonElement>(".question-options button")
    if(e.target===input.current){
      if(e.key==="Enter"){e.preventDefault();if(!e.repeat)send()}
      return
    }
    const index=Array.from(buttons).indexOf(e.target as HTMLButtonElement)
    if(index<0)return
    const n=Number(e.key)-1
    if(n>=0&&n<buttons.length){e.preventDefault();if(!e.repeat)choose(n);buttons[n].focus()}
    else if(e.key==="ArrowUp"||e.key==="ArrowDown"){
      e.preventDefault()
      buttons[(index+buttons.length+(e.key==="ArrowUp"?-1:1))].focus()
    }else if(e.key==="Enter"&&!multiple&&selected.includes(index)){e.preventDefault();if(!e.repeat)send()}
  }
  return <section className="question-card" aria-label={tr("问题")} onKeyDown={navigate}>
    <div className="question-header"><featureIcons.question/><span>{tr("问题")}</span>
      {question.options.length>1&&<span className="question-mode">{multiple?tr("多选"):tr("单选")}</span>}
      <span className="grow"/>
      {multiple&&selected.length>0&&<span aria-live="polite">{tr("已选择 {0} 个",selected.length)}</span>}
      <button className="glyph" aria-label={tr("关闭问题")} title={tr("关闭问题")} onClick={close}><X/></button>
    </div>
    <strong className="question-prompt" aria-live="polite" dir="auto">{question.prompt}</strong>
    <div className="question-options">
      {question.options.map((label,i)=><button key={i} type="button" aria-pressed={selected.includes(i)} onClick={()=>choose(i)}>
        <span className="choice-number" aria-hidden>{i+1}</span><span className="grow" dir="auto">{label}</span>
        {multiple?(selected.includes(i)?<SquareCheck/>:<Square/>):selected.includes(i)&&<Check/>}
      </button>)}
    </div>
    <div className="question-answer">
      <Pencil/>
      <textarea ref={input} aria-label={tr("自行撰写回复")} rows={1} value={text} placeholder={multiple&&choices.length?tr("补充说明（可选）"):tr("或自行撰写回复")} maxLength={4000}
        onChange={e=>{type(e.target.value);if(!multiple)select([]);e.target.style.height="auto";e.target.style.height=Math.min(84,e.target.scrollHeight)+"px"}}/>
      <VoiceInput input={input}/>
      <button className="question-skip" disabled={disabled} onClick={()=>answer(tr("跳过这个问题，请根据已有信息继续，不要假定已获得授权。"))}>{tr("跳过")}</button>
      <button className="question-send" disabled={!reply||disabled} onClick={send}>{tr("发送")}</button>
    </div>
  </section>
}
