import {useId,useLayoutEffect,useRef,useState,type ReactNode,type KeyboardEvent} from "react"
import {createPortal} from "react-dom"
import {Check,ChevronDown,Minus,type LucideIcon} from "lucide-react"
import {useTooltip} from "./useTooltip"
import "./choice.css"

type Props={
  title:string,value:string,options:Record<string,string>,set:(value:string)=>void,
  compareLabels?:(a:string,b:string)=>number,
  disabled?:boolean,icon?:LucideIcon,render?:(key:string)=>ReactNode
  multiple?:{values:string[],label:string,all:string}
}

// Keep focus on the trigger. Moving the highlight never changes the saved value.
export function Choice({title,value,options,set,disabled,icon:Icon,render,multiple,compareLabels}:Props){
  const {events,tooltip}=useTooltip(title)
  const id=useId(), trigger=useRef<HTMLButtonElement>(null), menu=useRef<HTMLDivElement>(null)
  const keys=Object.keys(options)
  if(compareLabels)keys.sort((a,b)=>compareLabels(options[a],options[b]))
  const selected=Math.max(0,keys.indexOf(value))
  const [active,highlight]=useState<number|null>(null)
  const open=active!==null&&!disabled
  const close=()=>highlight(null)
  function choose(index:number){
    if(multiple){set(keys[index]);return}
    close()
    if(keys[index]!==value)set(keys[index])
  }
  useLayoutEffect(()=>{
    if(!open){close();return}
    const anchor=trigger.current!, list=menu.current!
    function place(){
      const box=anchor.getBoundingClientRect(), gap=4, edge=8
      if(box.width===0){close();return}
      const below=innerHeight-box.bottom-gap-edge,above=box.top-gap-edge
      const up=list.scrollHeight+2>below&&above>below
      list.dataset.side=up?"top":"bottom"
      list.style.minWidth=Math.max(120,box.width)+"px"
      list.style.maxHeight=Math.max(0,Math.min(multiple?284:Infinity,up?above:below))+"px"
      const x=box.right-list.offsetWidth
      list.style.left=Math.round(Math.max(edge,Math.min(x,innerWidth-list.offsetWidth-edge)))+"px"
      list.style.top=Math.round(up?box.top-gap-list.offsetHeight:box.bottom+gap)+"px"
    }
    function dismiss(e:Event){
      if(e.target instanceof Node&&!anchor.contains(e.target)&&!list.contains(e.target))close()
    }
    place()
    const resize=new ResizeObserver(place)
    resize.observe(anchor)
    window.addEventListener("resize",place)
    window.addEventListener("blur",close)
    document.addEventListener("pointerdown",dismiss,true)
    document.addEventListener("scroll",dismiss,true)
    return()=>{
      resize.disconnect()
      window.removeEventListener("resize",place)
      window.removeEventListener("blur",close)
      document.removeEventListener("pointerdown",dismiss,true)
      document.removeEventListener("scroll",dismiss,true)
    }
  },[open,keys.length])
  useLayoutEffect(()=>{
    if(open)menu.current?.children[active]?.scrollIntoView({block:"nearest"})
  },[active,open])
  function key(e:KeyboardEvent<HTMLButtonElement>){
    if(e.nativeEvent.isComposing||e.ctrlKey||e.metaKey)return
    switch(e.key){
      case "Escape":if(!open)return;close();break
      case "Tab":close();return
      case "Home":highlight(0);break
      case "End":highlight(keys.length-1);break
      case "ArrowUp":highlight(open?Math.max(0,active-1):selected);break
      case "ArrowDown":highlight(open?Math.min(keys.length-1,active+1):selected);break
      case " ":case "Enter":if(open)choose(active);else highlight(selected);break
      default:return
    }
    e.preventDefault()
    e.stopPropagation()
  }
  return <>
    <button ref={trigger} className={Icon?"glyph choice-icon":"choice"} type="button" disabled={disabled}
      {...(Icon?events:{})} role="combobox" aria-label={title} title={Icon?undefined:title} aria-haspopup="listbox" aria-expanded={open}
      aria-controls={open?id:undefined} aria-activedescendant={open?id+"-"+active:undefined}
      onKeyDown={key} onBlur={()=>{events.onBlur();close()}} onClick={()=>{events.onPointerLeave();open?close():highlight(selected)}}>
      {Icon?<><Icon aria-hidden/>{!open&&tooltip}</>:<><span>{multiple?multiple.label:render?render(value):options[value]}</span><ChevronDown className="choice-arrow" aria-hidden/></>}
    </button>
    {open&&createPortal(
      <div id={id} ref={menu} className={"choice-menu"+(Icon?" compact-choice":"")} role="listbox" aria-label={title} aria-multiselectable={multiple?true:undefined} onMouseDown={e=>e.preventDefault()}>
        {keys.map((k,i)=>{
          const all=multiple?.all===k
          const checked=multiple?(all?multiple.values.length===keys.length-1:multiple.values.includes(k)):k===value
          const mixed=all&&!checked&&!!multiple?.values.length
          return <div key={k} id={id+"-"+i} role="option" aria-selected={checked}
            className={i===active?"highlight":""} onPointerMove={()=>highlight(i)} onClick={()=>choose(i)}>
            {multiple&&<span className={mixed?"mixed":""}>{mixed?<Minus/>:checked?<Check/>:null}</span>}
            {render?render(k):options[k]}{!multiple&&checked&&<Check aria-hidden/>}
          </div>
        })}
      </div>,trigger.current?.closest("dialog")||document.body)}
  </>
}
