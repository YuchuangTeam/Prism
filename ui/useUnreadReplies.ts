import {useEffect,useLayoutEffect,useRef,useState} from "react"

const key="prism.unreadReplies.v1"

function loadUnread():Set<string>{
  try{
    const ids=JSON.parse(localStorage.getItem(key)||"[]")
    if(Array.isArray(ids))return new Set(ids.filter(id=>typeof id==="string"))
  }catch{}
  return new Set()
}

function foreground(){return !document.hidden&&document.hasFocus()}

export function useUnreadReplies(id:string,atLatest:boolean){
  const [unread,setUnread]=useState(loadUnread)
  // The reply may finish long after the view that started it has changed.
  const visibleChat=useRef<string|undefined>(undefined)
  function forgetUnread(ids:string[]){
    setUnread(old=>{
      if(!ids.some(id=>old.has(id)))return old
      const next=new Set(old)
      for(const id of ids)next.delete(id)
      return next
    })
  }
  useLayoutEffect(()=>{
    visibleChat.current=atLatest?id:undefined
    if(!atLatest)return
    function read(){if(foreground())forgetUnread([id])}
    read()
    window.addEventListener("focus",read)
    document.addEventListener("visibilitychange",read)
    return()=>{
      window.removeEventListener("focus",read)
      document.removeEventListener("visibilitychange",read)
    }
  },[id,atLatest])
  useEffect(()=>{
    try{
      if(unread.size)localStorage.setItem(key,JSON.stringify([...unread]))
      else localStorage.removeItem(key)
    }catch{}
  },[unread])
  function replyFinished(chatId:string){
    if(visibleChat.current===chatId&&foreground())return
    setUnread(old=>old.has(chatId)?old:new Set(old).add(chatId))
  }
  return {unread,replyFinished,forgetUnread}
}
