import {useEffect,useState} from "react"
import {Infinity as Unlimited,Pause,PencilLine,Play,Trash2,X} from "lucide-react"
import {featureIcons} from "./Icons"
import {tr} from "./i18n"
import {useTooltip} from "./useTooltip"
import {ask} from "./Dialog"
import type {Goal,Message} from "./bridge"

export function goalCommand(text:string){
  const prefix=/^\s*\/(?:目标|goal)(?:\s+|$)/i.exec(text)
  return prefix?text.slice(prefix[0].length):undefined
}

export const goalLimit=2000

export function GoalChip({remove}:{remove:()=>void}){
  return <button type="button" className="goal-chip" title={tr("移除目标模式")} aria-label={tr("移除目标模式")}
    onMouseDown={e=>e.preventDefault()} onClick={remove}>
    <featureIcons.goal aria-hidden="true"/><X className="goal-chip-close" aria-hidden="true"/>{tr("目标")}
  </button>
}

export type GoalAction="paused"|"ended"|"delete"|{text:string}

export function changeGoal(goal:Goal,action:GoalAction):Goal|undefined{
  if(action==="delete")return undefined
  if(typeof action==="string")return {...goal,state:action,reason:undefined}
  if(goal.state==="complete"||goal.state==="ended")return {text:action.text,state:"saved",rounds:0,maxRounds:goal.roundBatch??goal.maxRounds}
  return {...goal,state:goal.state==="waiting"?"paused":goal.state,text:action.text,revised:goal.rounds>0||goal.messageIndex!==undefined,note:undefined,reason:undefined}
}

// New goals snapshot the preference. Old goals had no ceiling. Zero also means unlimited.
export function exhausted(goal:Goal){return !!goal.maxRounds&&goal.rounds>=goal.maxRounds}

export function enforceRoundLimit(goal:Goal|undefined):Goal|undefined{
  if(!goal||!exhausted(goal)||!["running","waiting"].includes(goal.state))return goal
  return {...goal,state:"paused",reason:tr("已达到执行轮次上限。点击继续可追加轮次。")}
}

function RoundMeter({goal,disabled,end}:{goal:Goal,disabled:boolean,end:()=>void}){
  const limit=goal.maxRounds||0,remaining=Math.max(0,limit-goal.rounds)
  const label=limit?tr("已执行{0}轮/最多{1}轮",goal.rounds,limit):tr("已执行{0}轮/不限",goal.rounds)
  const {events,tooltip}=useTooltip(label)
  async function details(){
    events.onPointerLeave()
    const done=goal.state==="complete"||goal.state==="ended"
    if(await ask({title:tr("执行轮次"),description:label,details:[[tr("目标"),goal.text],...(goal.reason||goal.note?[[tr("进度"),goal.reason||goal.note||""] as [string,string]]:[])],
      confirm:done?tr("关闭弹框"):tr("结束目标"),notice:done})&&!done)end()
  }
  return <>
    <button className={"goal-rounds"+(limit?"":" unlimited")} onClick={details} {...events} disabled={disabled} aria-label={label}>
      {limit?<span className={remaining>99?"large":""}>{remaining}</span>:<Unlimited/>}
    </button>{tooltip}
  </>
}

// A normal model stop is only a turn boundary. Only a verified decision can complete a goal.
export function afterRound(goal:Goal,reply:Message,history:Message[]):Goal{
  if(reply.error||reply.stopped)return {...goal,state:"paused",reason:reply.error}
  const review=reply.stats?.review
  if(reply.stats?.question)return {...goal,state:"waiting",note:review?.note||goal.note}
  if(review?.decision==="complete")return {...goal,state:"complete",note:review.note}
  if(review?.decision!=="continue")return {...goal,state:"paused",reason:review?.note||tr("未能确认进度，已暂停。")}
  // Truncated output can resume within the same stage. Avoid a runaway loop
  // when the model never has enough space to reach a final answer.
  if(reply.stats?.finish==="length"&&history.length-(goal.messageIndex??history.length)>=5&&
    [history.at(-2),history.at(-4)].every(m=>m?.stats?.finish==="length"))
    return {...goal,state:"paused",reason:tr("输出连续被截断，请调大上下文或输出上限后继续。")}
  if(goal.rounds>=3&&reply.text.trim()&&[history.at(-2),history.at(-4)].every(m=>m?.text.trim()===reply.text.trim()))
    return {...goal,state:"paused",reason:tr("连续三轮回复相同，已暂停。可补充信息或修改目标后继续。")}
  return {...goal,state:"running",note:review.note}
}

function elapsed(ms:number){
  const seconds=Math.floor(ms/1000)
  if(seconds>=3600)return Math.floor(seconds/3600)+tr("小时")+Math.floor(seconds%3600/60)+tr("分钟")
  return (seconds>=60?Math.floor(seconds/60)+tr("分钟"):"")+seconds%60+tr("秒")
}

type GoalProps={
  goal:Goal,reviewing:boolean,disabled:boolean,ready:boolean,edit:()=>void,
  start:()=>void,control:(action:GoalAction)=>void
}
export function GoalBar({goal,reviewing,disabled,ready,edit,start,control}:GoalProps){
  const active=goal.state==="running",waiting=goal.state==="waiting",done=goal.state==="complete"||goal.state==="ended"
  const [now,tick]=useState(Date.now)
  useEffect(()=>{
    if(!active||!goal.startedAt)return
    tick(Date.now())
    const timer=window.setInterval(()=>tick(Date.now()),1000)
    return()=>clearInterval(timer)
  },[active,goal.startedAt])
  const time=elapsed((goal.elapsedMs||0)+(active&&goal.startedAt?Math.max(0,now-goal.startedAt):0))
  const status={
    running:reviewing?tr("核对中"):time,saved:tr("已保存"),waiting:tr("等待回答"),paused:tr("已暂停"),
    complete:tr("已完成"),ended:tr("已结束")
  }[goal.state]
  const resume=ready?(goal.rounds||goal.messageIndex!==undefined?tr("继续目标"):tr("开始目标")):tr("加载模型")
  const detail=[goal.text,time,goal.reason||goal.note].filter(Boolean).join("\n")
  return <section className={"goal-bar "+goal.state} aria-label={tr("对话目标")}>
    <div className="goal-line">
      <button className="goal-label grow" title={detail} aria-label={tr("查看目标")} disabled={disabled} onClick={edit}>
        <featureIcons.goal/><strong>{tr("目标")} · {status}</strong><span>{goal.text}</span>
      </button>
      <RoundMeter goal={goal} disabled={disabled} end={()=>control("ended")}/>
      <button className="glyph" title={tr("编辑目标")} aria-label={tr("编辑目标")} disabled={disabled} onClick={edit}><PencilLine/></button>
      <button className="glyph goal-delete" title={tr("删除目标")} aria-label={tr("删除目标")} disabled={disabled} onClick={()=>control("delete")}><Trash2/></button>
      {active||waiting?<button className="glyph" aria-label={tr("暂停目标")} title={tr("暂停目标")} disabled={disabled} onClick={()=>control("paused")}><Pause/></button>:
        !done&&<button className="glyph" title={resume} aria-label={resume} disabled={disabled} onClick={start}><Play/></button>}
    </div>
    {goal.reason&&<div className="goal-note" role="status" title={goal.reason}>{goal.reason}</div>}
  </section>
}
