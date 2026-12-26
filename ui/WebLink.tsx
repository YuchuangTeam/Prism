import {useState,type ReactNode} from "react"
import {AppWindow,Copy,ExternalLink} from "lucide-react"
import type {Parent,Root,RootContent} from "mdast"
import {ActionMenu,type MenuPosition} from "./HistoryMenu"
import {rpc} from "./bridge"
import {reportError} from "./Dialog"
import {tr} from "./i18n"

export function webAddress(value:string){
  if(!/^https?:\/\/[^/?#]/i.test(value)||/[\s\\\x00-\x1f\x7f]/.test(value))return false
  try{
    const url=new URL(value)
    return !!url.hostname&&!url.username&&!url.password&&url.hostname.replace(/\.+$/,"")!=="prism.local"
  }catch{return false}
}

// Keep prose punctuation outside the link, including a closing parenthesis
// around a URL, while retaining balanced path parentheses and IPv6 brackets.
function splitLinks(text:string){
  const pieces:(string|{url:string})[]=[]
  let end=0
  for(const match of text.matchAll(/https?:\/\/[^\s<>"\x60，。！？、；：“”‘’（）【】《》]+/gi)){
    let url=match[0].replace(/[.,:;!?']+$/,"")
    for(const [left,right] of [["(",")"],["[","]"]]){
      let extra=url.split(right).length-url.split(left).length
      while(extra-- > 0&&url.endsWith(right))url=url.slice(0,-1)
    }
    if(!webAddress(url))continue
    if(match.index!>end)pieces.push(text.slice(end,match.index))
    pieces.push({url})
    end=match.index!+url.length
  }
  if(end<text.length)pieces.push(text.slice(end))
  return pieces
}

// GFM covers ordinary links. Fill in bare IPv6 URLs and separate surrounding
// Chinese punctuation without changing authored Markdown links or code blocks.
export function remarkWebLinks(){
  function visit(parent:Parent){
    parent.children=parent.children.flatMap((node):RootContent[]=>{
      const literal=node.type==="link"&&node.children.length===1&&node.children[0].type==="text"&&node.children[0].value===node.url
      if(node.type==="text"||literal){
        const text=node.type==="text"?node.value:node.url
        if(!/https?:\/\//i.test(text))return [node]
        return splitLinks(text).map(part=>typeof part==="string"?{type:"text",value:part}:
          {type:"link",url:part.url,children:[{type:"text",value:part.url}]})
      }
      if("children" in node&&node.type!=="link"&&node.type!=="linkReference")visit(node)
      return [node]
    })
  }
  return (tree:Root)=>visit(tree)
}

export function TextLinks({text}:{text:string}){
  return <>{splitLinks(text).map((part,i)=>typeof part==="string"?part:
    <WebLink key={i} url={part.url}>{part.url}</WebLink>)}</>
}

type Props={url:string,children:ReactNode,title?:string,className?:string}
export function WebLink({url,children,title,className="inline-link"}:Props){
  const [menu,setMenu]=useState<MenuPosition>()
  if(!webAddress(url))return <span>{children}</span>
  function run(action:"link"|"externalLink"|"browse"|"copy"){
    setMenu(undefined)
    void rpc(action,action==="copy"?{text:url}:{url}).catch(reportError)
  }
  return <>
    <button className={className} role="link" title={title||url} onClick={()=>run("link")}
      onContextMenu={e=>{
        e.preventDefault()
        e.stopPropagation()
        const anchor=e.currentTarget,bounds=anchor.getBoundingClientRect()
        setMenu({anchor,x:e.clientX||bounds.left,y:e.clientY||bounds.bottom})
      }}>{children}</button>
    {menu&&<ActionMenu menu={menu} close={()=>setMenu(undefined)} label={tr("链接菜单")}>
      <button role="menuitem" onClick={()=>run("externalLink")}><ExternalLink/>{tr("在外部浏览器打开")}</button>
      <button role="menuitem" onClick={()=>run("browse")}><AppWindow/>{tr("在内置浏览器打开")}</button>
      <hr/>
      <button role="menuitem" onClick={()=>run("copy")}><Copy/>{tr("复制链接")}</button>
    </ActionMenu>}
  </>
}
