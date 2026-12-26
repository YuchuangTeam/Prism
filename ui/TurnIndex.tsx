import {tr} from "./i18n"
import {useLayoutEffect,useRef,useState,type RefObject} from "react"
import type {Message} from "./bridge"
import "./turn-index.css"

function excerpt(answer?:Message){
  if(!answer||answer.working)return tr("正在生成回答…")
  if(answer.error)return tr("这轮回复失败")
  if(answer.stopped)return tr("已停止回答")
  return answer.text.replace(/^\s*(?:#{1,6} |> )/gm,"").replace(/!?(\[[^\]]*\])\([^)]+\)/g,(_,s:string)=>s.slice(1,-1))
    .replace(/^(?:```|~~~)[^\n]*$/gm,"").replace(/\*\*([^*]+)\*\*|`([^`\n]+)`/g,"$1$2").replace(/\s+/g," ").trim()
}

// Each tick follows one user question. Tool steps and reasoning stay in the transcript.
export function TurnIndex({messages,thread,onJump}:{
  messages:Message[],thread:RefObject<HTMLDivElement|null>,onJump:()=>void
}){
  const rail=useRef<HTMLDivElement>(null)
  const [current,mark]=useState(0)
  const [preview,show]=useState<{index:number,top:number}>()
  const turns=messages.flatMap((m,i)=>m.role==="user"?[{question:m,answer:messages[i+1]}]:[])
  const count=turns.length
  useLayoutEffect(()=>{
    const el=thread.current
    if(!el||count<2)return
    const questions=el.querySelectorAll<HTMLElement>(".column > .user-reply")
    const track=()=>{
      const focus=el.getBoundingClientRect().top+Math.min(95,el.clientHeight*.3)
      let low=0,high=questions.length-1
      if(el.scrollHeight-el.scrollTop-el.clientHeight<=12)low=high
      while(low<high){
        const mid=Math.ceil((low+high)/2)
        if(questions[mid].getBoundingClientRect().top<=focus)low=mid
        else high=mid-1
      }
      mark(low)
    }
    const resize=new ResizeObserver(track)
    resize.observe(el);resize.observe(el.firstElementChild!)
    el.addEventListener("scroll",track,{passive:true})
    track()
    return()=>{resize.disconnect();el.removeEventListener("scroll",track)}
  },[count,thread])
  useLayoutEffect(()=>{
    const list=rail.current
    if(!list||list.matches(":hover")||list.contains(document.activeElement))return
    const tick=list.children[current] as HTMLElement|undefined
    if(tick)list.scrollTop=tick.offsetTop+(tick.offsetHeight-list.clientHeight)/2
  },[current,count])
  if(count<2)return null
  function inspect(index:number){
    const list=rail.current!,el=thread.current!
    const row=list.children[index].getBoundingClientRect()
    const height=el.clientHeight
    const margin=Math.min(58,height/2)
    const y=row.top+row.height/2-el.getBoundingClientRect().top
    show({index,top:Math.max(margin,Math.min(y,height-margin))})
  }
  function jump(index:number){
    const el=thread.current!,question=el.querySelectorAll(".column > .user-reply")[index]
    if(!question)return
    onJump()
    el.scrollTop+=question.getBoundingClientRect().top-el.getBoundingClientRect().top-16
    show(undefined)
  }
  const turn=preview&&turns[preview.index]
  return <div className="turn-index" onMouseLeave={()=>show(undefined)}
    onBlur={e=>{if(!e.currentTarget.contains(e.relatedTarget))show(undefined)}}
    onKeyDown={e=>{
      if(e.key==="Escape"&&preview){e.stopPropagation();show(undefined)}
    }}>
    <div className="turn-rail" role="navigation" aria-label={tr("对话轮次")} ref={rail}
      onScroll={e=>{if(e.currentTarget.matches(":hover")){
        const over=e.currentTarget.querySelector<HTMLButtonElement>("button:hover")
        if(over)inspect(Number(over.dataset.index))
      }}}>
      {turns.map((_,i)=><button key={i} data-index={i} aria-label={tr("跳转到第 {0} 轮对话",i+1)} aria-current={current===i?"location":undefined}
        tabIndex={current===i?0:-1} className={preview?.index===i?"inspecting":""}
        onMouseEnter={()=>inspect(i)} onMouseMove={()=>{if(preview?.index!==i)inspect(i)}}
        onFocus={e=>{if(e.currentTarget.matches(":focus-visible"))inspect(i)}}
        onClick={()=>jump(i)} onKeyDown={e=>{
          const next:Record<string,number>={ArrowUp:i-1,ArrowDown:i+1,Home:0,End:count-1}
          if(!Object.hasOwn(next,e.key))return
          e.preventDefault()
          const tick=rail.current?.children[Math.max(0,Math.min(count-1,next[e.key]))] as HTMLButtonElement
          tick.scrollIntoView({block:"nearest"});tick.focus({preventScroll:true})
        }}/>)}
    </div>
    {preview&&turn&&<div key={preview.index} className="turn-peek" style={{top:preview.top}}>
      <section role="region" aria-label={tr("第 {0} 轮摘要",preview.index+1)}>
        <strong>{turn.question.text}</strong><p>{excerpt(turn.answer)}</p>
      </section>
    </div>}
  </div>
}
