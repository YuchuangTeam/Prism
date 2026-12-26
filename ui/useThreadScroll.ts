import {useCallback,useLayoutEffect,useRef,useState} from "react"

// A streaming reply can shrink by a full reasoning panel between two paints.
// Keep the unused height below the last item and spend it as the reply grows.
// Measure the column alone, excluding the spacer, to avoid resize feedback.
export function useThreadScroll(id:string,empty:boolean,view?:string){
  const thread=useRef<HTMLDivElement>(null)
  const follow=useRef(true)
  const [pinned,setPinned]=useState(true)
  const position=useRef({top:0,width:0,working:false,space:0})
  const scroll=useCallback(()=>{
    const el=thread.current
    if(!el)return
    position.current.top=el.scrollTop
    follow.current=el.scrollHeight-el.scrollTop-el.clientHeight<=12
    setPinned(follow.current)
  },[])
  const bottom=useCallback(()=>{
    const el=thread.current
    if(!el)return
    el.scrollTop=el.scrollHeight
    scroll()
  },[scroll])
  const layout=useCallback(()=>{
    const el=thread.current
    const column=el?.firstElementChild
    if(!el||!column||!el.clientHeight)return
    const pos=position.current
    const working=column.lastElementChild?.hasAttribute("data-working")??false
    const width=el.clientWidth
    const maxGap=working||pos.working?Math.min(220,el.clientHeight*.48):pos.space
    const space=width===pos.width&&maxGap>0?
      Math.min(Math.ceil(maxGap),Math.max(0,Math.round(pos.top+el.clientHeight-column.getBoundingClientRect().height))):0
    if(space!==pos.space)el.style.setProperty("--reply-space",space+"px")
    pos.space=space
    pos.width=width
    pos.working=working
    if(follow.current)bottom()
    else{
      // Restore a reader's position if the browser clamped it on collapse.
      if(space>0&&el.scrollTop<pos.top)el.scrollTop=pos.top
      scroll()
    }
  },[bottom,scroll])
  useLayoutEffect(()=>{
    const el=thread.current
    if(!el)return
    el.style.removeProperty("--reply-space")
    position.current={top:0,width:0,working:false,space:0}
    const resize=new ResizeObserver(layout)
    resize.observe(el)
    resize.observe(el.firstElementChild!)
    layout()
    return()=>resize.disconnect()
  },[empty,id,view,layout])
  return {thread,follow,pinned,bottom,scroll,layout}
}
