import {tr} from "./i18n"
import {LoaderCircle} from "lucide-react"
import {modelName,type Model,type Status} from "./bridge"
import {ModelIcon} from "./ModelIcon"
import {useTooltip} from "./useTooltip"

const labels=()=>({connecting:tr("正在连接"),empty:tr("未选择模型"),loading:tr("加载中"),ready:tr("已加载"),idle:tr("未加载"),failed:tr("加载失败"),missing:tr("不可用"),remote:tr("自定义")})
type Props={selected:string,model?:Model,status?:Status,pending:string,ready:boolean,open:()=>void}

function modelState({selected,model,status,pending,ready}:Props):keyof ReturnType<typeof labels>{
  if(model?.remote)return "remote"
  if(!status)return "connecting"
  if(!selected)return "empty"
  if(ready)return "ready"
  const instance=status.instances.find(i=>i.model===selected)
  if(pending===selected||instance?.status==="loading"||
    status.jobs.some(job=>job.kind==="load"&&job.state==="running"&&job.model===selected))return "loading"
  if(instance?.error||instance?.status==="failed")return "failed"
  return model?.ready?"idle":"missing"
}

export function SidebarModel(props:Props){
  const {selected,model,open}=props
  const state=modelState(props)
  const name=selected&&!model&&selected.startsWith("remote:")?tr("自定义模型已移除"):selected?modelName(model,selected):tr("模型")
  const description=name+" · "+(model?.remote?.baseUrl||labels()[state])
  const {events,tooltip}=useTooltip(description,"start")
  return <>
    <button className="sidebar-model" aria-label={tr("模型")} aria-description={description} data-state={state} {...events} onClick={open}>
      <ModelIcon name={model?.name} id={selected}/>
      <span className="grow">
        <span className="sidebar-model-name">{name}</span>
        <small>{state==="loading"||state==="connecting"?<LoaderCircle className="spin"/>:<span className="dot"/>}{labels()[state]}</small>
      </span>
    </button>
    {tooltip}
  </>
}
