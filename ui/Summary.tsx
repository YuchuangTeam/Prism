import {tr} from "./i18n"
import {ModelIcon} from "./ModelIcon"
import {ChevronRight,Globe,Paperclip,Wrench,ArrowUpRight,MessagesSquare,Clock3} from "lucide-react"
import {names,providers,rpc,type Chat,type Step} from "./bridge"
import {reportError} from "./Dialog"
import {FileTag} from "./FileTag"
import {tokenUnit} from "./units"

type Props={chat:Chat,model:string,ready:boolean,remote?:boolean,context?:number,choose:()=>void,sources:(steps:Step[])=>void}
export function Summary({chat,model,ready,remote,context,choose,sources}:Props){
  const tools=chat.messages.flatMap(m=>m.parts?.flatMap(p=>p.kind==="tool"?[p.step]:[])||[])
  const files=chat.messages.flatMap(m=>m.files||[])
  const hits=tools.flatMap(t=>t.hits||[])
  const pages=Array.from(new Map(hits.map(h=>[h.url,h])).values())
  const messages=chat.messages.filter(m=>m.role==="user").length
  const last=chat.messages.at(-1)?.stats
  const statuses:Record<string,string>={done:tr("已完成"),running:tr("运行中"),asking:tr("等待授权"),denied:tr("已拒绝"),error:tr("失败"),stopped:tr("已停止")}
  return <div className="digest">
    <button className="digest-model" onClick={choose}>
      <ModelIcon name={model}/><span className="grow"><strong title={model}>{model}</strong><small>{remote?tr("自定义"):ready?tr("已加载"):tr("未加载")}{context?" · "+Math.round(context/1024)+tr("K 上下文"):""}</small></span><ChevronRight/>
    </button>
    <section>
      <h3>{tr("对话")}</h3>
      <div className="digest-line"><MessagesSquare/>{tr("提问")}<span>{tr("{0} 次",messages)}</span></div>
      {!!last?.generated&&<div className="digest-line"><Clock3/>{tr("最近生成")}<span>{last.generated.toLocaleString()} {tokenUnit(last.generated)}</span></div>}
    </section>
    {!!tools.length&&<section><h3>{tr("工具调用")}<span>{tools.length}</span></h3>
      {tools.map((t,i)=><details key={i}>
        <summary><Wrench/><span className="grow">{names[t.name]||t.name}</span><small>{(t.provider&&providers[t.provider])||statuses[t.state]||t.state}</small><ChevronRight/></summary>
        <p>{t.input}</p>{t.info&&<small>{t.info}</small>}
      </details>)}
    </section>}
    {!!files.length&&<section><h3>{tr("附件")}<span>{files.length}</span></h3>
      {files.map((f,i)=><details key={i}><summary><Paperclip/><span className="grow" title={f.name}>{f.name}</span><ChevronRight/></summary>
        {f.jpeg?<FileTag file={f}/>:<p>{f.text.slice(0,450)}{f.text.length>450?"…":""}</p>}
      </details>)}
    </section>}
    {!!pages.length&&<section><h3>{tr("网页来源")}<span>{pages.length}</span></h3>
      {pages.slice(0,5).map(h=><button className="digest-site" key={h.url} title={h.title+"\n"+h.url} onClick={()=>rpc("link",{url:h.url}).catch(reportError)}>
        <Globe/><span className="grow">{h.title||h.url}</span><ArrowUpRight/>
      </button>)}
      <button className="digest-all" onClick={()=>sources(tools.filter(t=>t.hits?.length))}>{tr("查看全部来源")}<ChevronRight/></button>
    </section>}
  </div>
}
