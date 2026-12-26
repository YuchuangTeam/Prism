import {ToolInput} from "./ToolCode"
import {featureIcons,ToolIcon} from "./Icons"
import {useState,type KeyboardEvent} from "react"
import {CornerDownLeft} from "lucide-react"
import {names,rpc,type Step} from "./bridge"
import {reportError} from "./Dialog"
import {tr} from "./i18n"

export function PermissionCard({step,settings}:{step:Step,settings:()=>void}){
  const [pending,setPending]=useState(false)
  const [current,highlight]=useState(0)
  const label=names[step.name]||tr("未知工具")
  const request=step.name==="get_current_time"?tr("查看当前时间"):step.name==="calculate"?tr("计算表达式"):label
  const choices=[["once",tr("允许一次")]]
  if(!step.onceOnly){
    const grant=["chat",tr("本次对话允许")]
    if(["workspace_delete","workspace_move","git_stage","git_branch","git_commit","memory_save","skill_run","mcp_list","mcp_call","image_generate","image_edit","video_analyze","audio_transcribe","mysql_query","postgres_query","schedule_create","schedule_manage","background_start","background_manage","workspace_write","workspace_edit","image_resize","shell","python","http_request","task","computer_screenshot","computer_browser","geocode"].includes(step.name))choices.unshift(grant)
    else choices.push(grant)
    if(step.host)choices.push(["site",tr("始终允许读取")+" "+step.host])
  }
  choices.push(["reject",tr("拒绝")])
  async function answer(index:number){
    if(pending)return
    setPending(true)
    try{await rpc("approve",{token:step.token,answer:choices[index][0]})}
    catch(e){setPending(false);reportError(e as Error)}
  }
  function navigate(e:KeyboardEvent<HTMLDivElement>){
    if(e.nativeEvent.isComposing||e.ctrlKey||e.altKey||e.metaKey)return
    const buttons=e.currentTarget.querySelectorAll<HTMLButtonElement>(".decisions button")
    const index=Array.from(buttons).indexOf(e.target as HTMLButtonElement)
    const next=e.key==="ArrowUp"?index-1:e.key==="ArrowDown"?index+1:e.key==="Home"?0:e.key==="End"?buttons.length-1:null
    if(next!==null){e.preventDefault();buttons[(next+buttons.length)%buttons.length].focus()}
    else if(/^[1-4]$/.test(e.key)&&+e.key<=buttons.length&&!e.repeat){e.preventDefault();void answer(+e.key-1)}
  }
  return <section className="permission question-card" aria-label={tr("授权{0}",label)}>
    <div className="permit-top question-header">
      <ToolIcon name={step.name}/><span className="grow">{tr("工具授权")}</span>
      <button className="glyph" aria-label={tr("工具与授权")} title={tr("工具与授权")} onClick={settings}><featureIcons.tools/></button>
    </div>
    <strong className="question-prompt" aria-live="polite">{tr("允许{0}吗？",request)}</strong>
    {step.input&&<ToolInput step={step} approval/>}
    <small>{step.info}</small>
    <div className="decisions" onKeyDown={navigate} onMouseLeave={e=>{
      const index=Array.from(e.currentTarget.children).indexOf(document.activeElement!)
      highlight(Math.max(0,index))
    }}>
      {choices.map(([value,text],i)=><button type="button" key={value} aria-label={text} disabled={pending}
        onPointerMove={()=>highlight(i)} onFocus={()=>highlight(i)} onClick={()=>answer(i)} className={current===i?"highlight":""}>
        <span className="choice-number" aria-hidden="true">{i+1}</span><span className="grow">{text}</span>{current===i&&<CornerDownLeft aria-hidden="true"/>}
      </button>)}
    </div>
  </section>
}
