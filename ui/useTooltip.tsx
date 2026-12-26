import {useEffect,useState,type FocusEvent,type PointerEvent} from "react"
import {createPortal} from "react-dom"

export function useTooltip(label:string,align:"center"|"start"="center"){
  const [target,setTarget]=useState<{element:HTMLElement,rect:DOMRect}>()
  const anchor=target?.rect
  const show=(element:HTMLElement)=>setTarget({element,rect:element.getBoundingClientRect()})
  useEffect(()=>{
    if(!target)return
    const hide=()=>setTarget(undefined)
    // A streaming reply scrolls independently of the fixed composer.
    const scroll=(e:Event)=>{
      if(!(e.target instanceof Element)||e.target.contains(target.element))hide()
    }
    function dismiss(e:KeyboardEvent){
      if(e.key==="Escape")hide()
    }
    window.addEventListener("scroll",scroll,true)
    window.addEventListener("resize",hide)
    window.addEventListener("keydown",dismiss,true)
    return()=>{
      window.removeEventListener("scroll",scroll,true)
      window.removeEventListener("resize",hide)
      window.removeEventListener("keydown",dismiss,true)
    }
  },[target])
  const hide=()=>setTarget(undefined)
  const events={
    onPointerEnter:(e:PointerEvent<HTMLElement>)=>show(e.currentTarget),
    onPointerLeave:hide,onBlur:hide,
    onFocus:(e:FocusEvent<HTMLElement>)=>{if(e.currentTarget.matches(":focus-visible"))show(e.currentTarget)}
  }
  const tooltip=anchor&&createPortal(<span role="tooltip" className="action-tooltip" style={align==="start"?{
      left:anchor.left,bottom:innerHeight-anchor.top+6,transform:"none",
      whiteSpace:"normal",overflowWrap:"anywhere",maxWidth:Math.min(420,innerWidth-anchor.left-12)
    }:{
      left:Math.min(innerWidth-62,Math.max(62,anchor.left+anchor.width/2)),
      top:anchor.top>=40?anchor.top-34:anchor.bottom+6
    }}>{label}</span>,document.body)
  return {events,tooltip}
}
