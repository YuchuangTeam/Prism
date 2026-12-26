import {ContextMarkers} from "./ContextChanges"
import {featureIcons,ToolIcon} from "./Icons"
import {tr,LanguageContext} from "./i18n"
import {remarkWebLinks,TextLinks,WebLink,webAddress} from "./WebLink"
import {Fragment,memo,useContext,useState,useRef,useLayoutEffect} from "react"
import {ActionIcon,CopyButton,ToolInput,CodeBlock} from "./ToolCode"
import Markdown from "react-markdown"
import gfm from "remark-gfm"
import {BookOpen,ChevronRight,Clock3,LoaderCircle,RotateCcw,Split} from "lucide-react"
import {names,effortLabel,type Step,type Message,type Part,type Queued} from "./bridge"
import {SpeechButton} from "./Speech"
import type {Preferences} from "./Preferences"
import {FileTag} from "./FileTag"
import {english,speedUnit,tokenUnit} from "./units"

const Prose=memo(function Prose({text}:{text:string}){
  useContext(LanguageContext)
  return <div className="prose"><Markdown remarkPlugins={[gfm,remarkWebLinks]} components={{
    a:({href,children,node})=>{
      if(!href)return <span>{children}</span>
      const citation=/^\d{1,3}$/.test(codeText(node))
      // Markdown percent-escapes IPv6 brackets and international host names.
      // System.Uri needs a valid authority. Leave escaped paths and queries alone.
      const url=href.replace(/^(https?:\/\/)([^/?#]*%[^/?#]*)/i,(raw,scheme,host)=>{
        const address=scheme+host.replace(/^%5B([a-f0-9:.]+)%5D/i,"[$1]")
        return webAddress(address)?scheme+new URL(address).host:raw
      })
      return <WebLink url={url} className={citation?"inline-link citation":"inline-link"}>{children}</WebLink>
    },
    img:({alt})=><span>{alt||tr("图片")}</span>,
    code:({children})=>typeof children==="string"&&webAddress(children)?<WebLink url={children}>{children}</WebLink>:<code>{children}</code>,
    pre:({node})=><CodeBlock lang={getLang(node)} code={codeText(node).replace(/\n$/,"")}/>,
    table:({children})=><div className="table"><table>{children}</table></div>
  }}>{text}</Markdown></div>
})
function codeText(node:any):string{return node?.value??node?.children?.map(codeText).join("")??""}
function getLang(node:any){return (node?.children?.[0]?.properties?.className||[]).find((x:string)=>x.startsWith("language-"))?.slice(9)||""}

function Tool({step,working}:{step:Step,working?:boolean}){
  if(working&&step.state==="asking")return null
  const label=names[step.name]||tr("未知工具")
  const interrupted=step.state==="stopped"||(!working&&["asking","running"].includes(step.state))
  return <details className="step">
    <summary>{step.state==="running"&&working?<LoaderCircle className="spin"/>:<ToolIcon name={step.name}/>}
      <strong>{label}</strong><span>{interrupted?tr("已停止"):step.state==="running"?step.input:step.info}</span><ChevronRight/></summary>
    <ToolInput step={step}/>
    {step.hits?.map((hit,i)=><WebLink key={i} url={hit.url}>{hit.title||hit.url}</WebLink>)}
  </details>
}
function Reason({value,active}:{value:string,active:boolean}){
  const pane=useRef<HTMLDivElement>(null),follow=useRef(true)
  useLayoutEffect(()=>{
    const el=pane.current
    if(active&&el&&follow.current&&el.clientHeight)el.scrollTop=el.scrollHeight
  },[value,active])
  return <details className="reason" open={active}>
    <summary><ChevronRight/>{tr("思考过程")}</summary>
    <div ref={pane} tabIndex={0} onScroll={({currentTarget:el})=>{
      if(el.clientHeight)follow.current=el.scrollHeight-el.clientHeight-el.scrollTop<=3
    }}>{value.trim().replace(/\r\n?/g,"\n").replace(/\n(?:[ \t]*\n)+/g,"\n")}</div>
  </details>
}
function UserBubble({message,steer=false,pending=false}:{message:Pick<Message,"files"|"text">,steer?:boolean,pending?:boolean}){
  return <div className={"user-reply"+(steer?" steering":"")} aria-label={steer?tr("插话"):undefined}>
    <div className="files">{message.files?.map((f,i)=><FileTag key={i} file={f}/>)}</div>
    <div className="bubble"><TextLinks text={message.text}/></div>
    {pending&&<small className="pending-send" role="status"><Clock3 aria-hidden/>{tr("待发送")}</small>}
  </div>
}
function Process({parts,working,changes}:{parts:Part[],working?:boolean,changes?:Message["contextChanges"]}){
  return <>{parts.map((part,i)=><Fragment key={part.kind==="tool"?part.step.id:i}>
    {part.kind==="tool"?<Tool step={part.step} working={working}/>:part.kind==="steer"?<UserBubble message={part.message} steer/>:<>
      {part.reason&&<Reason value={part.reason} active={!!working&&i===parts.length-1&&!part.text.trim()}/>}
      {!!part.text.trim()&&<Prose text={part.text}/>}
    </>}
    <ContextMarkers changes={changes?.filter(c=>c.part===i+1)}/>
  </Fragment>)}</>
}

function elapsed(ms:number){
  if(ms<1000)return tr("用时不到 1秒")
  const total=Math.floor(ms/1000),hours=Math.floor(total/3600),minutes=Math.floor(total/60)%60
  return [tr("用时"),hours&&hours+tr("小时"),minutes&&minutes+tr("分钟"),total%60+tr("秒")].filter(Boolean).join(" ")
}

function ProcessDisclosure({parts,time,changes}:{parts:Part[],time?:number,changes?:Message["contextChanges"]}){
  const [expanded,toggle]=useState(false)
  const calls=parts.filter(p=>p.kind==="tool")
  const count=calls.filter(p=>p.step.state==="done"||p.step.state==="error").length
  const label=count?tr("执行工具")+" "+count+" "+tr("次"):calls.length?tr("工具请求")+" "+calls.length+" "+tr("次"):parts.length===1?tr("思考过程"):tr("处理过程")
  if(!parts.length)return time!=null?<div className="turn-time">{elapsed(time)}</div>:null
  return <section className="turn-process">
    <button className="turn-trigger" aria-expanded={expanded} title={expanded?tr("收起本轮过程"):tr("展开本轮过程")}
      onClick={()=>toggle(!expanded)}>{time!=null?elapsed(time):label}<ChevronRight/></button>
    {expanded&&<div className="turn-details">
      {time!=null&&!!calls.length&&<small>{label}</small>}
      <Process parts={parts} changes={changes}/>
    </div>}
    {!expanded&&<>
      {parts.map((part,i)=><Fragment key={i}>
        {part.kind==="steer"&&<UserBubble message={part.message} steer/>}
        <ContextMarkers changes={changes?.filter(c=>c.part===i+1)}/>
      </Fragment>)}
    </>}
  </section>
}

// A tool-free model response ends the turn. Earlier text is still Markdown
// but belongs in the single elapsed-time disclosure with the steps it describes.
function Completed({parts,time,changes}:{parts:Part[],time?:number,changes?:Message["contextChanges"]}){
  const last=parts.at(-1)
  const final=last?.kind==="text"&&last.text.trim()?last:undefined
  const history=final?parts.slice(0,-1):parts
  if(final?.reason?.trim())history.push({...final,text:""})
  return <>
    <ProcessDisclosure parts={history} time={time} changes={changes}/>
    {final&&<Prose text={final.text}/>}
  </>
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

export const Reply=memo(function Reply({msg,index,branch,retry,sources,latest,prefs,speechId,pending}:{pending?:Queued[],prefs:Preferences,speechId:string,msg:Message,index:number,branch?:(index:number)=>void,latest:boolean,retry?:()=>void,sources?:(items:Step[])=>void}){
  useContext(LanguageContext)
  if(msg.role==="user"&&msg.goalRound)return <div className="user-reply goal-turn"><featureIcons.goal/>{tr("目标 · 第 {0} 轮",msg.goalRound)}</div>
  if(msg.role==="user")return <UserBubble message={msg}/>
  const question=msg.stats?.question
  if(question&&latest&&!msg.questionClosed&&!msg.text&&!msg.parts?.length)return <ContextMarkers changes={msg.contextChanges}/>
  const hits=msg.parts?.flatMap(p=>p.kind==="tool"&&p.step.hits?.length?[p.step]:[])||[]
  const parts=msg.parts||[]
  const last=parts.at(-1)
  const generating=msg.working&&(!last||last.kind==="steer"||last.kind==="tool"&&last.step.state!=="asking"||last.kind==="text"&&!last.text)
  const completed=!msg.working&&!msg.error&&!msg.stopped
  const copy=completed&&last?.kind==="text"&&last.text.trim()?last.text:parts.flatMap(p=>p.kind==="text"&&p.text.trim()?[p.text]:[]).join("\n\n")||msg.text
  const author=msg.model||"Prism"
  return <article className="reply" aria-label={author} data-working={msg.working||undefined}>
    <ContextMarkers changes={msg.contextChanges?.filter(c=>c.part===0)}/>
    {msg.working&&<div className="author"><img src="Mark.png"/>{author}</div>}
    {completed&&parts.length?<Completed parts={parts} time={msg.elapsedMs} changes={msg.contextChanges}/>:
      parts.length?<Process parts={parts} working={msg.working} changes={msg.contextChanges}/>:msg.text&&<Prose text={msg.text}/>}
    {question&&(!latest||msg.questionClosed)&&!msg.text.includes(question.prompt)&&<div className="asked-question"><featureIcons.question/>{question.prompt}</div>}
    {generating&&<div className="generating"><i/><i/><i/>{last?.kind==="text"?tr("思考中"):tr("生成中")}</div>}
    {msg.working&&prefs.liveCount&&!!msg.text&&<small className="live-count">{tr("已生成 {0} 个字符",Array.from(msg.text).length)}</small>}
    {msg.stopped&&<small>{tr("已停止回答")}</small>}
    {msg.error&&<small className="error" title={msg.error}>{latest?tr("回复失败"):msg.error}</small>}
    {msg.stats?.finish==="length"&&<p className="help">{tr("回答已达到长度限制。")}</p>}
    {!msg.working&&sources&&hits.length>0&&<button className="references" onClick={()=>sources(hits)}><BookOpen/>{hits.reduce((v,h)=>v+(h.hits?.length||0),0)} {tr("个来源")}</button>}
    {!msg.working&&<footer>
      {copy&&<CopyButton text={copy}/>}
      {copy&&<SpeechButton id={speechId} text={copy} prefs={prefs}/>}
      {branch&&copy&&!msg.error&&!msg.stopped&&<ActionIcon label={tr("分支到新聊天")} onClick={()=>branch(index)}>
        <Split aria-hidden="true" style={{transform:"rotate(90deg)"}}/>
      </ActionIcon>}
      {retry&&<ActionIcon label={tr("重新生成")} onClick={retry}><RotateCcw/></ActionIcon>}
      {msg.stats&&<ReplyStats msg={msg}/>}
    </footer>}
    <ContextMarkers changes={msg.contextChanges?.filter(c=>c.part==null)}/>
    {pending?.map(item=><UserBubble key={item.id} message={item} steer pending/>)}
  </article>
})
