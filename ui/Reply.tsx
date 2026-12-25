import {tr,LanguageContext} from "./i18n"
import {reportError} from "./Dialog"
import {memo,useContext,useState,type ReactNode} from "react"
import {useTooltip} from "./useTooltip"
import Markdown from "react-markdown"
import gfm from "remark-gfm"
import highlight from "rehype-highlight"
import {BookOpen,Check,ChevronRight,Copy,Globe,LoaderCircle,RotateCcw,ShieldCheck,Split,Wrench,SlidersHorizontal,ChevronDown} from "lucide-react"
import {rpc,names,effortLabel,type Step,type Message,type Part} from "./bridge"
import {FileTag} from "./FileTag"
import {english,speedUnit,tokenUnit} from "./units"

function ActionIcon({label,onClick,children}:{label:string,onClick:()=>void,children:ReactNode}){
  const {events,tooltip}=useTooltip(label)
  return <button aria-label={label} className="glyph" onClick={onClick} {...events}>
    {children}{tooltip}
  </button>
}
function CopyButton({text,code=false}:{text:string,code?:boolean}){
  const [ok,setOk]=useState(false)
  return <ActionIcon label={ok?tr("已复制"):code?tr("复制代码"):tr("复制 Markdown")}
    onClick={()=>rpc("copy",{text}).then(()=>{setOk(true);setTimeout(()=>setOk(false),1500)}).catch(reportError)}>
    {ok?<Check/>:<Copy/>}
  </ActionIcon>
}
const Prose=memo(function Prose({text}:{text:string}){
  useContext(LanguageContext)
  return <div className="prose"><Markdown remarkPlugins={[gfm]} rehypePlugins={[highlight]} components={{
    a:({href,children,node})=>{
      if(!href?.startsWith("https://"))return <span>{children}</span>
      const citation=/^\d{1,3}$/.test(codeText(node))
      return <button className={citation?"inline-link citation":"inline-link"} onClick={()=>rpc("link",{url:href}).catch(reportError)}>{children}</button>
    },
    img:({alt})=><span>{alt||tr("图片")}</span>,
    pre:({children,node})=><section className="code"><div><span>{getLang(node)}</span>
      <CopyButton code text={codeText(node).trimEnd()}/></div><pre>{children}</pre></section>,
    table:({children})=><div className="table"><table>{children}</table></div>
  }}>{text}</Markdown></div>
})
function codeText(node:any):string{return node?.value??node?.children?.map(codeText).join("")??""}
function getLang(node:any){return (node?.children?.[0]?.properties?.className||[]).find((x:string)=>x.startsWith("language-"))?.slice(9)||tr("代码")}

function Tool({step,tools,working}:{step:Step,tools?:()=>void,working?:boolean}){
  const [more,setMore]=useState(false)
  const Icon=step.name==="web_search"?Globe:step.name==="web_fetch"?BookOpen:Wrench
  const answer=(answer:string)=>{setMore(false);rpc("approve",{token:step.token,answer}).catch(reportError)}
  const label=names[step.name]||tr("未知工具")
  if(step.state==="asking"&&working&&tools)return <section className="permission" aria-label={tr("授权{0}",label)}>
    <div className="permit-top"><div className="toolbadge"><Icon/></div><b>{tr("允许{0}吗？",label)}</b><ActionIcon label={tr("工具与授权")} onClick={tools}><SlidersHorizontal/></ActionIcon></div>
    <div className="query">{step.input}</div>
    <small>{step.info}</small>
    <div className="decisions">
      <button className="refuse" onClick={()=>answer("reject")}>{tr("拒绝")}</button>
      {!step.onceOnly&&step.host&&<button title={tr("信任此网站")} className="more-options" onClick={()=>setMore(!more)}><ChevronDown/>{tr("更多")}</button>}
      {!step.onceOnly&&<button className="small" onClick={()=>answer("chat")}>{tr("本次对话允许")}</button>}
      <button className="primary" onClick={()=>answer("once")}>{tr("允许一次")}</button>
    </div>
    {more&&<button className="site-choice" onClick={()=>answer("site")}><ShieldCheck/> {tr("始终允许读取")} {step.host}</button>}
  </section>
  const interrupted=step.state==="stopped"||(!working&&["asking","running"].includes(step.state))
  return <details className="step">
    <summary>{step.state==="running"&&working?<LoaderCircle className="spin"/>:<Icon/>}
      <strong>{label}</strong><span>{interrupted?tr("已停止"):step.state==="running"?step.input:step.info}</span><ChevronRight/></summary>
    <p>{step.input}</p>
    {step.hits?.map((hit,i)=><button key={i} className="inline-link" onClick={()=>rpc("link",{url:hit.url}).catch(reportError)}>{hit.title||hit.url}</button>)}
  </details>
}
function Process({parts,working,tools}:{parts:Part[],working?:boolean,tools?:()=>void}){
  return <>{parts.map((part,i)=>part.kind==="tool"?<Tool key={i} step={part.step} tools={tools} working={working}/>:
    <div key={i}>
      {part.reason&&<details className="reason" open={!!working&&i===parts.length-1&&!part.text.trim()}>
        <summary><ChevronRight/>{tr("思考过程")}</summary>
        <div>{part.reason.trim().replace(/\r\n?/g,"\n").replace(/\n(?:[ \t]*\n)+/g,"\n")}</div>
      </details>}
      {!!part.text.trim()&&<Prose text={part.text}/>}
    </div>)}</>
}

function elapsed(ms:number){
  if(ms<1000)return tr("用时不到 1秒")
  const total=Math.floor(ms/1000),hours=Math.floor(total/3600),minutes=Math.floor(total/60)%60
  return [tr("用时"),hours&&hours+tr("小时"),minutes&&minutes+tr("分钟"),total%60+tr("秒")].filter(Boolean).join(" ")
}

function ProcessDisclosure({parts,tools,time}:{parts:Part[],tools?:()=>void,time?:number}){
  const [expanded,toggle]=useState(false)
  const calls=parts.filter(p=>p.kind==="tool")
  const count=calls.filter(p=>p.step.state==="done"||p.step.state==="error").length
  const label=count?tr("执行工具")+" "+count+" "+tr("次"):calls.length?tr("工具请求")+" "+calls.length+" "+tr("次"):parts.length===1?tr("思考过程"):tr("处理过程")
  if(!parts.length)return time!=null?<div className="turn-time">{elapsed(time)}</div>:null
  return <section className="turn-process">
    <button className="turn-trigger" aria-expanded={expanded} title={expanded?tr("收起本轮过程"):tr("展开本轮过程")}
      onClick={()=>toggle(!expanded)}>{time!=null?elapsed(time):label}<ChevronRight/></button>
    {expanded&&<div className="turn-details">
      {!!calls.length&&<small>{label}</small>}
      <Process parts={parts} tools={tools}/>
    </div>}
  </section>
}

function CompletedTime({at}:{at:number}){
  const d=new Date(at)
  if(!Number.isFinite(d.getTime()))return null
  const pad=(v:number)=>String(v).padStart(2,"0")
  const day=[d.getFullYear(),pad(d.getMonth()+1),pad(d.getDate())].join("-")
  const clock=[d.getHours(),d.getMinutes(),d.getSeconds()].map(pad).join(":")
  return <time dateTime={d.toISOString()}>{day} {clock}</time>
}

function ReplyStats({msg}:{msg:Message}){
  const stats=msg.stats!
  const en=english()
  const values:string[]=[]
  if(msg.model&&msg.effort)values.push(msg.model+(en?" ("+msg.effort+")":"（"+effortLabel(msg.effort)+"）"))
  if(stats.rate>0)values.push(stats.rate.toFixed(1)+" "+speedUnit())
  // Older tool turns only recorded the final request's input, not the full turn.
  const partial=stats.total==null&&msg.parts?.some(p=>p.kind==="tool")
  const total=stats.total??stats.context?.used??(!partial&&stats.prompt>0?stats.prompt+stats.generated:0)
  if(total>0){
    const label=partial?(en?"Last request ":tr("末次请求")+" "):(en?"Total ":tr("共")+" ")
    const estimated=stats.estimatedTotal??stats.context?.estimated
    values.push(label+(estimated?(en?"≈":tr("约")+" "):"")+total.toLocaleString(en?"en-US":"zh-CN")+" "+tokenUnit(total))
  }
  if(!values.length&&!msg.completedAt)return null
  const label=values.join(" · ")
  return <small className="reply-stats">
    <span title={label}>{label}</span>
    {msg.completedAt!=null&&<CompletedTime at={msg.completedAt}/>}
  </small>
}

export const Reply=memo(function Reply({msg,index,branch,retry,tools,sources,latest}:{msg:Message,index:number,branch?:(index:number)=>void,latest:boolean,retry?:()=>void,tools?:()=>void,sources?:(items:Step[])=>void}){
  useContext(LanguageContext)
  if(msg.role==="user")return <div className="user-reply"><div className="files">{msg.files?.map((f,i)=><FileTag key={i} file={f}/>)}</div><div className="bubble">{msg.text}</div></div>
  const hits=msg.parts?.flatMap(p=>p.kind==="tool"&&p.step.hits?.length?[p.step]:[])||[]
  const parts=msg.parts||[]
  const last=parts.at(-1)
  const generating=msg.working&&(!last||last.kind==="tool"&&last.step.state!=="asking"||last.kind==="text"&&!last.text)
  // Only a completed last assistant turn is the answer. Preserve every preceding part for inspection.
  const final=!msg.working&&!msg.error&&!msg.stopped&&last?.kind==="text"&&last.text.trim()?last:null
  const previous=final?parts.slice(0,-1):[]
  if(final?.reason)previous.push({...final,text:""})
  const copy=final?.text||msg.text
  const author=msg.model||"Prism"
  return <article className="reply" aria-label={author}>
    {msg.working&&<div className="author"><img src="Mark.png"/>{author}</div>}
    {final?<><ProcessDisclosure parts={previous} tools={tools} time={msg.elapsedMs}/><Prose text={final.text}/></>:
      parts.length?<Process parts={parts} working={msg.working} tools={tools}/>:msg.text&&<Prose text={msg.text}/>}
    {generating&&<div className="generating"><i/><i/><i/>{last?.kind==="text"?tr("思考中"):tr("生成中")}</div>}
    {msg.stopped&&<small>{tr("已停止回答")}</small>}
    {msg.error&&<small className="error" title={msg.error}>{latest?tr("回复失败"):msg.error}</small>}
    {msg.stats?.finish==="length"&&<p className="help">{tr("回答已达到长度限制。")}</p>}
    {!msg.working&&sources&&hits.length>0&&<button className="references" onClick={()=>sources(hits)}><BookOpen/>{hits.reduce((v,h)=>v+(h.hits?.length||0),0)} {tr("个来源")}</button>}
    {!msg.working&&<footer>
      {copy&&<CopyButton text={copy}/>}
      {branch&&copy&&!msg.error&&!msg.stopped&&<ActionIcon label={tr("分支到新聊天")} onClick={()=>branch(index)}>
        <Split aria-hidden="true" style={{transform:"rotate(90deg)"}}/>
      </ActionIcon>}
      {retry&&<ActionIcon label={tr("重新生成")} onClick={retry}><RotateCcw/></ActionIcon>}
      {msg.stats&&<ReplyStats msg={msg}/>}
    </footer>}
  </article>
})
