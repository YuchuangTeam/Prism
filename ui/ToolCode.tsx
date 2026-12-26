import {memo,useEffect,useRef,useState,type ReactNode} from "react"
import {Check,Copy} from "lucide-react"
import {createLowlight,all} from "lowlight"
import {rpc,type Step} from "./bridge"
import {tr} from "./i18n"
import {useTooltip} from "./useTooltip"
import {reportError} from "./Dialog"

export function ActionIcon({label,onClick,children}:{label:string,onClick:()=>void,children:ReactNode}){
  const {events,tooltip}=useTooltip(label)
  return <button aria-label={label} className="glyph" onClick={onClick} {...events}>
    {children}{tooltip}
  </button>
}
export function CopyButton({text,code=false}:{text:string,code?:boolean}){
  const [ok,setOk]=useState(false)
  return <ActionIcon label={ok?tr("已复制"):code?tr("复制代码"):tr("复制 Markdown")}
    onClick={()=>rpc("copy",{text}).then(()=>{setOk(true);setTimeout(()=>setOk(false),1500)}).catch(reportError)}>
    {ok?<Check/>:<Copy/>}
  </ActionIcon>
}
// One shared registry for fenced Markdown, file previews and command panels.
const syntax=createLowlight(all)
syntax.registerAlias({xml:["vue","svelte","astro","svg"],javascript:["mjs","cjs"],typescript:["mts","cts"],bash:["zsh","bashrc"],csharp:["csx"],json:["jsonc","jsonl"],cpp:["hpp","hxx"],powershell:["psm1","psd1"]})
type Token=ReturnType<typeof syntax.highlight>["children"][number]
function token(node:Token,i:number):ReactNode {
  if(node.type==="text")return node.value
  if(node.type!=="element")return null
  const classes=node.properties.className
  return <span key={i} className={Array.isArray(classes)?classes.join(" "):undefined}>{node.children.map(token)}</span>
}
const Highlight=memo(function Highlight({lang,code}:{lang:string,code:string}){
  const language=lang.toLowerCase()
  if(!syntax.registered(language))return <>{code}</>
  try{return <>{syntax.highlight(language,code).children.map(token)}</>}
  catch{return <>{code}</>}
})

export function CodeBlock({lang,code,folder,tool=false}:{lang:string,code:string,folder?:string,tool?:boolean}){
  const ref=useRef<HTMLDivElement>(null)
  const [render,setRender]=useState(!tool)
  useEffect(()=>{
    if(!tool)return
    const details=ref.current?.closest("details")
    if(!details||details.open){setRender(true);return}
    const show=()=>setRender(true)
    details.addEventListener("toggle",show,{once:true})
    return()=>details.removeEventListener("toggle",show)
  },[tool])
  return <div className={tool?"code tool-code":"code"} ref={ref}>
    <div><span>{lang||tr("代码")}</span>{folder&&<span className="code-path" title={folder}>{folder}</span>}
      <CopyButton code text={code}/></div>
    <pre dir="ltr" tabIndex={0}><code className="hljs">{render?<Highlight lang={lang} code={code}/>:code}</code></pre>
  </div>
}

export function ToolInput({step,approval=false}:{step:Step,approval?:boolean}){
  if(["python","shell","sandbox"].includes(step.name)){
    // Historical steps have a language prefix. A pending approval also carries
    // the working directory on the first line. Neither belongs in copied code.
    const match=/^(Python|PowerShell|Bash|JavaScript) · /.exec(step.input)
    if(match){
      const body=step.input.slice(match[0].length)
      const line=step.state==="asking"&&step.name!=="sandbox"?body.indexOf("\n"):-1
      return <CodeBlock tool lang={match[1]} code={body.slice(line+1)} folder={line<0?undefined:body.slice(0,line)}/>
    }
  }
  if(step.name==="workspace_write"||step.name==="workspace_edit"){
    const newline=step.input.indexOf("\n")
    if(newline>0){
      const path=step.input.slice(0,newline)
      const lang=step.name==="workspace_edit"?"diff":path.split("/").at(-1)?.split(".").at(-1)||""
      return <CodeBlock tool lang={lang} folder={path} code={step.input.slice(newline+1)}/>
    }
  }
  return approval?<div className="query" dir="auto">{step.input}</div>:<p>{step.input}</p>
}
