import {useEffect,useRef,useState} from "react"
import {ChevronRight,Server,Square} from "lucide-react"
import {rpc} from "./bridge"
import {reportError} from "./Dialog"
import {tr} from "./i18n"
import {TextLinks} from "./WebLink"

type Service={runId:string,title:string,command:string,log:string,stopping:boolean}
type Props={chatId:string,projectId?:string,revision:number}
export function RunningServices({chatId,projectId,revision}:Props){
  const [rows,setRows]=useState<Service[]>([])
  const [pending,setPending]=useState<string[]>([])
  const sequence=useRef(0)
  useEffect(()=>{
    let closed=false,timer=0
    async function refresh(){
      const n=++sequence.current
      try{
        const data=await rpc<Service[]>("runningJobs",{chatId,projectId})
        if(n===sequence.current&&!closed)setRows(data)
      }catch{
        if(!closed)setRows([])
      }
      if(!closed)timer=window.setTimeout(refresh,2000)
    }
    void refresh()
    return ()=>{closed=true;window.clearTimeout(timer)}
  },[chatId,projectId,revision])
  async function stop(runId:string){
    setPending(ids=>[...ids,runId])
    const n=++sequence.current
    try{
      const data=await rpc<Service[]>("stopService",{chatId,projectId,runId})
      if(n===sequence.current)setRows(data)
    }catch(error){reportError(error as Error)}
    finally{setPending(ids=>ids.filter(id=>id!==runId))}
  }
  if(!rows.length)return null
  return <section className="running-services">
    <h3>{tr("后台服务")}<span>{rows.length}</span></h3>
    {rows.map(row=>{
      const busy=pending.includes(row.runId)||row.stopping
      const label=tr("停止服务 {0}",row.title)
      return <div className="running-service" key={row.runId}>
        <details>
          <summary title={row.title}><Server/><span className="grow">{row.title}</span><ChevronRight/></summary>
          <pre>{row.command}</pre>
          {row.log&&<pre><TextLinks text={row.log}/></pre>}
        </details>
        <button disabled={busy} aria-label={label} title={label} onClick={()=>void stop(row.runId)}>
          {!busy&&<Square/>}{busy?tr("正在停止"):tr("停止")}
        </button>
      </div>
    })}
  </section>
}
