import {featureIcons} from "./Icons"
import {tr} from "./i18n"
import {useLayoutEffect,useState,useRef,type KeyboardEvent,type RefObject} from "react"
import {createPortal} from "react-dom"
import {ChevronRight,Paperclip,Search,SquarePen} from "lucide-react"

const commands=()=>[
  ["new",tr("新对话"),tr("开始一段新对话"),SquarePen],
  ["goal",tr("目标"),tr("持续推进任务，直到完成"),featureIcons.goal],
  ["search",tr("搜索对话"),tr("查找历史对话"),Search],
  ["attach",tr("添加附件"),tr("选择文件或图片"),Paperclip],
  ["model",tr("模型"),tr("切换模型和思考强度"),featureIcons.models],
  ["permission",tr("权限"),tr("切换本次对话的授权模式"),featureIcons.tools]
] as const
export type Command=ReturnType<typeof commands>[number][0]
export function useSlash(input:RefObject<HTMLTextAreaElement|null>,draft:string,busy:boolean,run:(key:Command)=>void,canComposeGoal:boolean){
  const [show,visible]=useState(false),[active,highlight]=useState(0)
  const menu=useRef<HTMLDivElement>(null)
  const term=draft.slice(1).toLowerCase()
  const list=show&&/^\/[^/\s]*$/.test(draft)?commands().filter(([id,label,hint])=>
    (id!=="goal"||canComposeGoal)&&(!busy||id==="attach"||id==="permission"||id==="model")&&
    [id,label,hint,...(id==="goal"?["目标"]:[])].some(x=>x.toLowerCase().includes(term))):[]
  const open=list.length>0,index=Math.min(active,list.length-1)
  useLayoutEffect(()=>{
    if(!open)return
    const box=input.current!.closest(".composer")!,el=menu.current!
    function position(){
      const rect=box.getBoundingClientRect()
      el.style.width=rect.width+"px"
      el.style.left=rect.left+"px"
      const up=rect.top>150||rect.top>innerHeight-rect.bottom
      el.style.maxHeight=Math.min(320,(up?rect.top:innerHeight-rect.bottom)-12)+"px"
      el.style.top=(up?rect.top-4-el.offsetHeight:rect.bottom+4)+"px"
    }
    const observer=new ResizeObserver(position)
    observer.observe(box);observer.observe(el)
    window.addEventListener("resize",position)
    document.addEventListener("scroll",position,true)
    position()
    return()=>{observer.disconnect();window.removeEventListener("resize",position);document.removeEventListener("scroll",position,true)}
  },[open,input])
  useLayoutEffect(()=>{if(open)menu.current?.children[index]?.scrollIntoView({block:"nearest"})},[open,index])
  function choose(id:Command){visible(false);run(id)}
  function key(e:KeyboardEvent<HTMLTextAreaElement>){
    if(!open||e.nativeEvent.isComposing||e.shiftKey)return false
    switch(e.key){
      case "ArrowUp":highlight((index-1+list.length)%list.length);break
      case "ArrowDown":highlight((index+1)%list.length);break
      case "Escape":visible(false);break
      case "Enter":case "Tab":choose(list[index][0]);break
      default:return false
    }
    e.preventDefault();e.stopPropagation();return true
  }
  return {key,change:()=>{highlight(0);visible(true)},dismiss:()=>visible(false),
    props:{"aria-controls":open?"commands":undefined,"aria-activedescendant":open?"command-"+index:undefined},
    popup:open&&createPortal(<div id="commands" className="composer-menu commands" role="listbox" aria-label={tr("快捷命令")} ref={menu}
      onMouseDown={e=>e.preventDefault()}>
      {list.map(([id,label,hint,Icon],i)=><button key={id} role="option" aria-selected={i===index} id={"command-"+i} tabIndex={-1}
        onMouseMove={()=>highlight(i)} onClick={()=>choose(id)}><Icon/>{label}<span className="grow">{hint}</span>
        {(id==="model"||id==="permission")&&<ChevronRight/>}
      </button>)}
    </div>,document.body)}
}
