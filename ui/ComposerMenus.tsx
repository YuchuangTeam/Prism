import {featureIcons} from "./Icons"
import {tr} from "./i18n"
import {ModelIcon} from "./ModelIcon"
import {compareModelNames} from "./catalog"
import {useLayoutEffect,useRef,useState,type KeyboardEvent} from "react"
import {createPortal} from "react-dom"
import {Check,ChevronDown,Hand,ShieldAlert,ShieldCheck} from "lucide-react"
import {contextSize,effortLabel,effortOptions,protocols,modelName,type Model,type AccessMode,type Status} from "./bridge"
import {useTooltip} from "./useTooltip"

// A portal keeps the two linked panels clear of the thread and scroll containers.
export function usePopup(disabled:boolean,sidePanel=false){
  const anchor=useRef<HTMLButtonElement>(null),popup=useRef<HTMLDivElement>(null)
  const [visible,show]=useState(false)
  const open=visible&&!disabled
  const close=()=>{show(false);anchor.current?.focus({preventScroll:true})}
  useLayoutEffect(()=>{
    if(!open){show(false);return}
    const button=anchor.current!,menu=popup.current!
    const hide=()=>show(false)
    function place(){
      const rect=button.getBoundingClientRect()
      if(!rect.width||button.closest("[inert]")){hide();return}
      const above=rect.top-14, below=innerHeight-rect.bottom-14
      const up=above>=Math.min(menu.scrollHeight+2,300)||above>=below
      const minLeft=sidePanel&&innerWidth>=618?290:8
      menu.style.setProperty("--room",Math.max(80,up?above:below)+"px")
      menu.style.left=Math.round(Math.min(innerWidth-menu.offsetWidth-8,Math.max(minLeft,sidePanel?rect.right-menu.offsetWidth:rect.left)))+"px"
      menu.style.top=Math.round(up?rect.top-6-menu.offsetHeight:rect.bottom+6)+"px"
      menu.dataset.side=up?"top":"bottom"
      const detail=menu.querySelector<HTMLElement>(".model-detail")
      const row=menu.querySelector<HTMLElement>(".quick-model.preview")
      if(detail&&row)detail.style.top=Math.min(innerHeight-8-detail.offsetHeight-menu.offsetTop,row.getBoundingClientRect().top-menu.offsetTop)+"px"
    }
    function dismiss(e:Event){
      if(e.target instanceof Node&&!menu.contains(e.target)&&!button.contains(e.target))hide()
    }
    place()
    const resize=new ResizeObserver(place)
    resize.observe(menu);resize.observe(button)
    const update=new MutationObserver(place)
    update.observe(menu,{subtree:true,attributes:true,attributeFilter:["class"],childList:true})
    menu.addEventListener("scroll",place,true)
    document.addEventListener("pointerdown",dismiss,true)
    document.addEventListener("focusin",dismiss,true)
    window.addEventListener("blur",hide)
    window.addEventListener("resize",place)
    const initial=menu.querySelector('input')||menu.querySelector<HTMLElement>('button[aria-checked=true],.preview')||menu.querySelector<HTMLElement>('[role=tab][aria-selected=true]')||menu.querySelector('button')
    initial?.focus({preventScroll:true})
    const current=initial instanceof HTMLInputElement?menu.querySelector('[aria-checked=true]'):initial
    current?.scrollIntoView({block:"nearest"})
    return()=>{
      update.disconnect();resize.disconnect()
      menu.removeEventListener("scroll",place,true)
      document.removeEventListener("pointerdown",dismiss,true)
      document.removeEventListener("focusin",dismiss,true)
      window.removeEventListener("blur",hide)
      window.removeEventListener("resize",place)
    }
  },[open,sidePanel])
  function key(e:KeyboardEvent){
    if(e.nativeEvent.isComposing||e.target instanceof HTMLInputElement&&["Home","End"].includes(e.key))return
    if(e.key==="Escape"){e.preventDefault();e.stopPropagation();close();return}
    if(!popup.current||e.altKey||e.ctrlKey)return
    const choices=Array.from(popup.current.querySelectorAll<HTMLButtonElement>("[role=menuitemradio]"))
    if(!choices.length)return
    const at=choices.indexOf(e.target as HTMLButtonElement)
    let next
    switch(e.key){
      case "ArrowDown":next=(at+1)%choices.length;break
      case "ArrowUp":next=at<=0?choices.length-1:at-1;break
      case "Home":next=0;break
      case "End":next=choices.length-1;break
      default:return
    }
    e.preventDefault();choices[next].focus()
  }
  return {open,close,trigger:{ref:anchor,"aria-expanded":open,disabled,onClick:()=>show(!open),
    onKeyDown:(e:KeyboardEvent)=>{if(e.key==="ArrowUp"||e.key==="ArrowDown"){e.preventDefault();show(true)}}},
    panel:{ref:popup,onKeyDown:key}}
}

export const accessModes=()=>[
  {key:"ask",label:tr("每次询问"),icon:Hand,description:tr("每次调用工具前都询问，包括联网搜索")},
  {key:"auto",label:tr("自动审批"),icon:ShieldCheck,description:tr("自动搜索和计算，首次访问网站、读写工作区、执行命令或操控电脑前询问")},
  {key:"full",label:tr("完全访问"),icon:ShieldAlert,description:tr("直接使用已启用的工具，包括写入文件和以当前用户执行命令")}
] as const

export function AccessPicker({value,disabled,onChange}:{value:AccessMode,disabled:boolean,onChange:(v:AccessMode)=>void}){
  const modes=accessModes()
  const {open,close,trigger,panel}=usePopup(disabled)
  const {label,icon:Icon}=modes.find(m=>m.key===value)!
  return <>
    <button className={"access "+value} aria-label={tr("设置工具权限")} aria-haspopup="menu" title={label} {...trigger}>
      <Icon/><span>{label}</span><ChevronDown className="choice-arrow"/>
    </button>
    {open&&createPortal(<div className="composer-menu access-list" role="menu" aria-label={tr("本次对话权限")} {...panel}>
      {modes.map(({key,label,icon:Glyph,description})=>
        <button className={key} key={key} role="menuitemradio" aria-checked={value===key} aria-label={label}
          onClick={()=>{close();if(key!==value)onChange(key)}}>
          <Glyph/><span className="grow"><b>{label}</b><small>{description}</small></span>{value===key&&<Check/>}
        </button>)}
    </div>,document.body)}
  </>
}

function LoadedMark(){
  const {events,tooltip}=useTooltip(tr("已加载"))
  return <span className="model-loaded" role="img" aria-label={tr("已加载")} {...events}>
    <i className="dot online"/>{tooltip}
  </span>
}
type ModelProps={models:Model[],manage:()=>void,status?:Status,contexts:Record<string,number>,value:string,
  modelEffort:(model:Model)=>string,deferred:boolean,disabled:boolean,choose:(model:string,effort?:string)=>void}
export function ModelPicker({models:all,manage,status,contexts,value,modelEffort,deferred,disabled,choose}:ModelProps){
  const modelTabs=[{id:"local",label:tr("本地")},{id:"custom",label:tr("自定义")}] as const
  const {open,close,trigger,panel}=usePopup(disabled,true)
  const [hover,preview]=useState(""),[source,setSource]=useState<typeof modelTabs[number]["id"]>()
  const models=all.filter(m=>m.ready)
  const running=(id:string)=>status?.instances.find(i=>i.model===id&&i.status==="ready")
  const current=models.find(m=>m.id===value)
  const tab=source??(current?.custom?"custom":"local")
  const list=models.filter(m=>!!m.custom===(tab==="custom"))
  if(open)list.sort((a,b)=>compareModelNames(modelName(a),modelName(b)))
  // Keep the tabs stationary when switching to a shorter list above the composer.
  const height=(custom:boolean)=>models.reduce((h,m)=>h+(!!m.custom!==custom?0:m.remote||m.displayName!==m.label?48:36),0)
  const menuHeight=Math.min(324,Math.max(height(true)+40,height(false),132))
  const detail=list.find(m=>m.id===hover)
  const context=detail&&(running(detail.id)?.context||contexts[detail.id]||detail.context)
  const select=(model:Model,setting?:string)=>{close();choose(model.id,setting)}
  useLayoutEffect(()=>{if(!open){setSource(undefined);preview("")}},[open])
  return <>
    <button className="pick" title={tr("选择模型和思考强度")} aria-label={tr("选择模型")} aria-haspopup="dialog" {...trigger}>
      <ModelIcon name={current?.name} id={value}/><span>{current?.label||modelName(current,value.startsWith("remote:")?"":value)}</span>{!!current?.efforts?.length&&<small>{effortLabel(modelEffort(current))}</small>}{deferred&&<span className="next-model">{tr("下轮生效")}</span>}<ChevronDown className="choice-arrow"/>
    </button>
    {open&&createPortal(<div className="composer-menu model-list" role="dialog" aria-label={tr("模型和思考强度")} {...panel}
      onMouseLeave={()=>preview("")}
      onMouseOver={e=>{
        if(e.target!==e.currentTarget&&!(e.target as HTMLElement).closest(".quick-model,.model-detail"))preview("")
      }}
      onKeyDown={e=>{
        if(e.key==="ArrowLeft"||e.key==="ArrowRight"){
          const target=e.target as HTMLElement
          if(target.matches('[role=tab]')){
            const next=target.parentElement?.querySelector<HTMLButtonElement>('[aria-selected=false]')
            next?.focus();next?.click()
          }else if(target.closest(".strength")){
            const sibling=e.key==="ArrowLeft"?target.previousElementSibling:target.nextElementSibling
            const next=sibling||panel.ref.current?.querySelector(".preview")
            if(next instanceof HTMLElement)next.focus()
          }else if(target.dataset.model){
            preview(target.dataset.model)
            requestAnimationFrame(()=>panel.ref.current?.querySelector<HTMLButtonElement>(".strength [aria-pressed=true]")?.focus())
          }
          e.preventDefault();return
        }
        panel.onKeyDown(e)
      }}>
      <div className="segments" role="tablist" aria-label={tr("模型来源")}>{modelTabs.map(({id,label})=>
        <button key={id} role="tab" aria-selected={tab===id} aria-controls="model-options" tabIndex={tab===id?0:-1}
          className={tab===id?"on":""} onFocus={()=>preview("")} onClick={()=>{preview("");setSource(id)}}>{label}</button>)}</div>
      <div id="model-options" key={tab} className="model-options" role="menu" aria-label={tr("对话模型")} style={{height:menuHeight-(tab==="custom"?40:0)}}>
        {list.map(m=><button role="menuitemradio" aria-checked={value===m.id} key={m.id} className={"quick-model"+(m===detail?" preview":"")}
          data-model={m.id} onFocus={e=>{if(panel.ref.current?.contains(e.relatedTarget))preview(m.id)}}
          onMouseEnter={()=>preview(m.id)} onClick={()=>select(m)}>
          <ModelIcon name={m.name} id={m.id}/>
          <span className="quick-model-info">
            <span className="quick-model-label"><span>{m.displayName||modelName(m)}</span>{running(m.id)&&<LoadedMark/>}</span>
            {m.remote?<small>{m.displayName!==m.name?m.name:protocols[m.remote.protocol]} · {new URL(m.remote.baseUrl).host}</small>:m.displayName!==m.label&&<small>{m.version}</small>}
          </span>
          {m.id===value&&<Check className="model-selected"/>}
        </button>)}
        {!list.length&&<p>{tab==="custom"?tr("暂无自定义模型"):tr("请先从左侧“模型”添加本地模型")}</p>}
      </div>
      {tab==="custom"&&<div className="manage-remote"><button onClick={()=>{close();manage()}}><featureIcons.models/>{tr("模型管理")}</button></div>}
      {detail&&<section className="model-detail">
        <strong>{modelName(detail)}</strong>
        <p>{[running(detail.id)?tr("已加载"):detail.remote?protocols[detail.remote.protocol]:detail.custom?tr("自定义模型"):tr("本地模型"),detail.gb?detail.gb.toFixed(1)+" GB":"",context?contextSize(context)+" "+tr("上下文"):""].filter(Boolean).join(" · ")}</p>
        {detail.remote&&<small className="model-endpoint">{detail.remote.baseUrl}</small>}
        {detail.efforts?.length?<><small>{tr("思考强度")}</small>
        <div className="strength" role="group" aria-label={tr("思考强度")}>
          {Object.keys(effortOptions(detail)).map(k=><button key={k} aria-pressed={k===modelEffort(detail)} onClick={()=>select(detail,k)}>{effortLabel(k)}</button>)}
        </div></>:<small>{detail.remote?tr("思考强度由服务决定"):tr("使用模型默认设置")}</small>}
      </section>}
    </div>,document.body)}
  </>
}
