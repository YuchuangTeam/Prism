import {featureIcons} from "./Icons"
import {tr} from "./i18n"
import {useState} from "react"
import {ChevronRight,Eye,Plus} from "lucide-react"
import {Choice} from "./Choice"
import {ModelIcon} from "./ModelIcon"
import {contextSize,efforts,type RemoteModel} from "./bridge"
import {chatWindow} from "./ContextStatus"

export type Draft=Pick<RemoteModel,"modelId"|"displayName"|"vision"|"mode"|"efforts"|"maxOutput">&{
  contexts:number[],defaultContext:number
}
type Patch=(fields:Partial<Draft>)=>void
const presets=[4,8,16,32,64,128,200,256,400,512,1024].map(n=>n*1024)
const ordered=(values:number[])=>[...new Set(values)].sort((a,b)=>a-b)
export function modelDraft(model?:RemoteModel):Draft{
  if(!model)return {modelId:"",mode:"default",efforts:[],vision:false,contexts:[200*1024],defaultContext:200*1024,maxOutput:0}
  const {stops,initial}=chatWindow(model.context,model.contexts,undefined,model.defaultContext)
  return {...model,contexts:stops,defaultContext:initial}
}

export function draftIssue(m:Draft,ids:string[]){
  const id=m.modelId.trim()
  if(!id)return tr("请填写模型 ID。")
  if(ids.indexOf(id)!==ids.lastIndexOf(id))return tr("模型 ID 重复。")
  if(m.mode==="effort"&&!m.efforts.length)return tr("请至少选择一个思考档位。")
  if(!Number.isSafeInteger(m.maxOutput)||m.maxOutput<0||m.maxOutput>10000000)return tr("最大输出应为 1 至 10,000,000 之间的整数。")
  if(m.contexts.length&&m.maxOutput>m.contexts.at(-1)!)return tr("最大输出不能超过模型的上下文上限。")
  return ""
}

function Windows({row,patch}:{row:Draft,patch:Patch}){
  const [extra,setExtra]=useState<number[]>([])
  const [custom,edit]=useState<string>()
  const selected=row.contexts
  const sizes=ordered([...presets,...extra,...selected])
  // Prefix integer keys so the select-all action stays first.
  const options={all:tr("全选上下文窗口"),...Object.fromEntries(sizes.map(n=>["w"+n,contextSize(n)]))}
  function apply(values:number[]){
    const contexts=ordered(values)
    const fallback=contexts.filter(n=>n<=row.defaultContext).at(-1)??contexts[0]??0
    patch({contexts,defaultContext:fallback})
  }
  function change(key:string){
    if(key==="all"){apply(selected.length===sizes.length?[]:sizes);return}
    const n=Number(key.slice(1))
    if(!presets.includes(n))setExtra(ordered([...extra,n]))
    apply(selected.includes(n)?selected.filter(v=>v!==n):[...selected,n])
  }
  const value=Number(custom)
  const canAdd=Number.isSafeInteger(value)&&value>0&&value<=100000000
  function add(){
    if(!canAdd)return
    setExtra(ordered([...extra,value]))
    apply([...selected,value]);edit(undefined)
  }
  return <>
    <div>
      <div className="model-inline">{tr("支持的上下文窗口")}
        <button type="button" onClick={()=>edit(custom==null?"":undefined)}>{custom==null?<><Plus/>{tr("自定义长度")}</>:tr("取消")}</button>
      </div>
      <Choice title={tr("支持的上下文窗口")} value="all" options={options} set={change}
        multiple={{values:selected.map(n=>"w"+n),all:"all",label:selected.length?tr("已选择 {0} 个",selected.length):tr("使用服务默认值")}}/>
      {custom!=null&&<div className="model-inline extra-window">
        <input type="number" min="1" max="100000000" autoFocus aria-label={tr("自定义上下文长度（词元）")} placeholder={tr("输入词元数")} value={custom} onChange={e=>edit(e.target.value)}
          onKeyDown={e=>{if(e.key==="Enter"){e.preventDefault();add()}else if(e.key==="Escape"){e.preventDefault();edit(undefined)}}}/>
        <button type="button" className="plain" disabled={!canAdd} onClick={add}>{tr("添加档位")}</button>
      </div>}
    </div>
    <div className="form-pair">
      <div>{tr("默认上下文窗口")}
        <Choice title={tr("默认上下文窗口")} disabled={!selected.length} value={String(row.defaultContext)}
          options={selected.length?Object.fromEntries(selected.map(n=>[String(n),contextSize(n)])):{0:tr("服务默认")}}
          set={n=>patch({defaultContext:Number(n)})}/>
      </div>
      <label>{tr("最大输出（词元）")}<input type="number" min="1" max={Math.min(selected.at(-1)||10000000,10000000)} value={row.maxOutput||""} placeholder={tr("服务默认")} onChange={e=>patch({maxOutput:Number(e.target.value)})}/></label>
    </div>
  </>
}

export function ModelCapabilities({row:m,patch,index,issue,protocol}:{
  row:Draft,patch:Patch,index:number,issue:string,protocol:RemoteModel["protocol"]
}){
  const [open,toggle]=useState(index===0)
  const name=m.displayName?.trim()||m.modelId.trim()
  const thinking=m.mode!=="default"
  const modes={effort:tr("指定思考强度"),toggle:tr("思考开关 · 兼容 Qwen"),deepseek:tr("DeepSeek 思考模式")}
  const levels=Object.keys(efforts).filter(k=>k!=="default"&&k!=="on"&&(protocol!=="messages"||k!=="minimal"))
  const window=m.defaultContext?contextSize(m.defaultContext):tr("服务默认")
  return <section className="capability-card">
    <button type="button" className="capability-toggle" aria-expanded={open} onClick={()=>toggle(!open)}>
      <ModelIcon name={m.modelId}/><strong title={name}>{name||tr("模型")+" "+(index+1)}</strong>
      {!open&&<small className={issue?"red":""}>{issue||window}</small>}
      <ChevronRight/>
    </button>
    {open&&<div className="model-form capabilities">
      <p>{tr("视觉{0}，思考模式{1}，{2}。",m.vision?tr("已启用"):tr("未启用"),thinking?tr("已启用"):tr("未启用"),m.defaultContext?tr("默认上下文")+" "+window:tr("上下文由服务决定"))}</p>
      <label>{tr("显示名称")}<input maxLength={256} value={m.displayName??m.modelId} onChange={e=>patch({displayName:e.target.value})} placeholder={m.modelId||tr("默认使用模型 ID")}/></label>
      <label>{tr("模型 ID")}<input maxLength={256} spellCheck={false} value={m.modelId} onChange={e=>patch({modelId:e.target.value})}/></label>
      <Windows row={m} patch={patch}/>
      <div>{tr("能力")}<div className="capability-options">
        <button type="button" aria-pressed={m.vision} onClick={()=>patch({vision:!m.vision})}><Eye/>{tr("视觉")}</button>
        <button type="button" aria-pressed={thinking} onClick={()=>patch({mode:thinking?"default":"effort",efforts:[]})}><featureIcons.reasoning/>{tr("思考模式")}</button>
      </div></div>
      {thinking&&protocol==="chat"&&<div>{tr("思考方式")}<Choice title={tr("思考方式")} value={m.mode} options={modes}
        set={v=>patch({mode:v as Draft["mode"],efforts:[]})}/></div>}
      {m.mode==="effort"&&<div>{tr("思考强度")}<div className="capability-options levels">{levels.map(k=>
        <button type="button" aria-pressed={m.efforts.includes(k)} key={k} onClick={()=>
          patch({efforts:levels.filter(v=>v===k?!m.efforts.includes(k):m.efforts.includes(v))})}>{efforts[k]}</button>)}</div></div>}
      {issue&&<small className="red">{issue}</small>}
    </div>}
  </section>
}
