import {useEffect,useState,type FocusEvent,type PointerEvent} from "react"
import {createPortal} from "react-dom"

export function useTooltip(label:string,align:"center"|"start"="center"){
  const [anchor,setAnchor]=useState<DOMRect>()
  useEffect(()=>{
    if(!anchor)return
    const hide=()=>setAnchor(undefined)
    function dismiss(e:KeyboardEvent){
      if(e.key==="Escape")hide()
    }
    window.addEventListener("scroll",hide,true)
    window.addEventListener("resize",hide)
    window.addEventListener("keydown",dismiss,true)
    return()=>{
      window.removeEventListener("scroll",hide,true)
      window.removeEventListener("resize",hide)
      window.removeEventListener("keydown",dismiss,true)
    }
  },[anchor])
  const hide=()=>setAnchor(undefined)
  const events={
    onPointerEnter:(e:PointerEvent<HTMLElement>)=>setAnchor(e.currentTarget.getBoundingClientRect()),
    onPointerLeave:hide,onBlur:hide,
    onFocus:(e:FocusEvent<HTMLElement>)=>{if(e.currentTarget.matches(":focus-visible"))setAnchor(e.currentTarget.getBoundingClientRect())}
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
