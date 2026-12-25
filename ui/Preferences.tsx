import {tr,languageNames} from "./i18n"
import {useState,useRef,useEffect,useLayoutEffect,type ReactNode} from "react"
import {ArrowLeft,SlidersHorizontal,Globe,ShieldCheck,Box,Boxes,RefreshCw,Server,Brain,Keyboard,Monitor,Activity,PanelLeft,Image,ArrowUpRight,
  Archive,FileInput,Languages,PaintBucket,AudioLines,FileText,MemoryStick,SquareTerminal,MonitorCog,GitBranch,GitFork,FolderSearch,
  CodeXml,FlaskConical,AppWindow,MousePointer2,ListChecks,type LucideIcon} from "lucide-react"
import {SearchField} from "./SearchField"
import {effortFor,effortOptions,modelName,rpc,type Model} from "./bridge"
import {tokenUnit} from "./units"
import {useDialogVisible} from "./Dialog"
import {version as appVersion} from "../package.json"
import {Choice} from "./Choice"
import "./preferences.css"

function navigation(){return {
  settings:[tr("常规"),SlidersHorizontal,tr("对话 速度 思考 统计 自动压缩 上下文 预留 语言 简体中文 英文 English Language")],
  shortcuts:[tr("快捷键"),Keyboard,tr("发送 消息 快捷键 键盘 Enter Ctrl 换行 快捷方式")],
  appearance:[tr("外观"),PaintBucket,tr("主题 深色 浅色 侧栏 插画 配色 对话列表")],
  tools:[tr("工具与授权"),ShieldCheck,tr("权限 读取网页 网站 信任 授权 计算 时间 默认")],
  network:[tr("联网搜索"),Globe,tr("Exa Firecrawl Parallel Tavily TinyFish Bing DuckDuckGo 密钥 自动 搜索服务")],
  models:[tr("模型"),Box,tr("选择 加载 卸载 已安装 显存 量化版本 对话上下文 本地 专家模式 预测草稿 资源 图片识别 自定义 添加模型 OpenAI Anthropic Responses")],
  catalog:[tr("模型库"),Boxes,tr("下载 模型 目录 位置 安装 来源 量化版本")],
  update:[tr("引擎与更新"),RefreshCw,tr("检查更新 控制组件 Strata Engine 版本")],
  service:[tr("本地 API"),Server,tr("服务 端口 访问 连接 地址 密钥 局域网 模型 ID OpenAI Anthropic Responses Chat Completions Messages")],
  archive:[tr("已归档"),Archive,tr("对话 会话 项目 工作区 恢复 归档 永久删除")]
} as const}
export type Page=keyof ReturnType<typeof navigation>
export type Panel=Page|"sources"|"search"|"monitor"
type MenuItem=Page|[string,LucideIcon]
const navigationGroups=():[string,MenuItem[]][]=>[
  [tr("偏好设置"),["settings","shortcuts","appearance",[tr("语音"),AudioLines],[tr("数据导入"),FileInput]]],
  [tr("管理"),["tools","network",[tr("任务运行"),ListChecks],[tr("自定义指令"),FileText],[tr("记忆"),MemoryStick],[tr("电脑操控"),MousePointer2],[tr("内置浏览器"),AppWindow]]],
  [tr("模型管理"),["models","catalog","update"]],
  [tr("服务与连接"),["service"]],
  [tr("设备与连接"),[[tr("SSH 服务器"),SquareTerminal],[tr("远程设备"),MonitorCog]]],
  [tr("编码"),[["Git",GitBranch],["Worktrees",GitFork],[tr("工作区索引"),FolderSearch],[tr("代码安全"),CodeXml]]],
  [tr("其他"),["archive",[tr("实验功能"),FlaskConical]]]
]
export function PageFrame({page,open,back,children,waiting,progress}:{
  page:Page,open:(p:Page)=>void,back:()=>void,children:ReactNode,waiting?:boolean,progress:ReactNode
}){
  const [query,setQuery]=useState("")
  const search=useRef<HTMLInputElement>(null)
  const content=useRef<HTMLDivElement>(null)
  const list=useRef<HTMLDivElement>(null)
  const pages=navigation()
  const term=query.trim().toLowerCase()
  const match=(key:MenuItem)=>(typeof key==="string"?pages[key][0]+" "+pages[key][2]:key[0]).toLowerCase().includes(term)
  const visibleGroups=navigationGroups().map(([label,items])=>({label,items:items.filter(match)})).filter(group=>group.items.length)
  const first=visibleGroups.flatMap(group=>group.items).find((item):item is Page=>typeof item==="string")
  useEffect(()=>{
    function onKey(e:KeyboardEvent){
      if(e.ctrlKey&&e.key==="f"){e.preventDefault();search.current?.focus();search.current?.select()}
    }
    window.addEventListener("keydown",onKey)
    return()=>window.removeEventListener("keydown",onKey)
  },[])
  useEffect(()=>{if(content.current)content.current.scrollTop=0},[page])
  useLayoutEffect(()=>{
    if(!query)list.current?.querySelector('[aria-current="page"]')?.scrollIntoView({block:"nearest"})
  },[page,query])
  function select(key:Page){setQuery("");open(key)}
  return <div className="preferences">
    <aside className="pref-side" aria-label={tr("设置导航")}>
      <button className="back" onClick={back} title={tr("返回应用 (Esc)")}><ArrowLeft/>{tr("返回应用")}</button>
      <SearchField label={tr("搜索设置")} ref={search} value={query} onChange={setQuery}
        onEnter={()=>{if(first)select(first)}}/>
      <div className="pref-list" ref={list}>
        {visibleGroups.map(({label,items})=><section key={label}>
          <h3>{label}</h3>
          {items.map(key=>{
            if(typeof key!=="string"){
              const [name,Icon]=key
              return <button key={name} disabled title={tr("暂未开放")}><Icon/>{name}</button>
            }
            const [name,Icon]=pages[key]
            return <button key={key} aria-current={key===page?"page":undefined} onClick={()=>select(key)}><Icon/>{name}</button>
          })}
        </section>)}
        {!visibleGroups.length&&<p className="pref-empty">{tr("没有匹配的设置")}</p>}
      </div>
      {waiting&&<button className="return-approval" onClick={back}><span className="dot waiting"/>{tr("返回处理授权")}<ArrowUpRight/></button>}
    </aside>
    <section className="pref-scroll" ref={content} aria-label={pages[page][0]}>
      <div className="pref-content">
        <h1>{pages[page][0]}</h1>
        {progress}
        {children}
      </div>
    </section>
  </div>
}
export function Group({title,action,children}:{title:string,action?:ReactNode,children:ReactNode}){
  return <section className="pref-group"><div className="group-head"><h2>{title}</h2>{action}</div><div className="pref-card">{children}</div></section>
}
export function Field({icon:Icon,label,info,children}:{icon:LucideIcon,label:string,info?:ReactNode,children?:ReactNode}){
  return <div className="pref-field">
    <span className="pref-icon"><Icon/></span>
    <div className="grow"><div className="field-name">{label}</div>{info&&<small>{info}</small>}</div>
    {children}
  </div>
}
export function Switch({label,on,set,disabled}:{label:string,on:boolean,set:(on:boolean)=>void,disabled?:boolean}){
  return <button type="button" className="pref-switch" aria-label={label} role="switch" aria-checked={on} disabled={disabled} onClick={()=>set(!on)}><span/></button>
}
const defaults={language:"zh-CN",theme:"system",lastModel:"",effort:"default",effortByModel:{} as Record<string,string>,
  send:"enter",statistics:true,art:true,sidebar:true,autoCompact:true,threshold:80,headroom:12.5}
export type Preferences=typeof defaults
const key="prism.preferences.v1"
export function readPreferences():Preferences {
  let prefs={...defaults}
  try{prefs={...defaults,...JSON.parse(localStorage.getItem(key)||"{}")}}catch{}
  prefs.language=prefs.language==="en"?"en":"zh-CN"
  document.documentElement.lang=prefs.language
  return prefs
}
export function usePreferences(){
  const [prefs,save]=useState(readPreferences)
  const dialogVisible=useDialogVisible()
  useEffect(()=>{
    try{localStorage.setItem(key,JSON.stringify(prefs))}catch{}
  },[prefs])
  useLayoutEffect(()=>{
    const system=window.matchMedia("(prefers-color-scheme: dark)")
    function update(){
      const root=document.documentElement
      root.dataset.theme=prefs.theme==="system"?(system.matches?"dark":"light"):prefs.theme
      const colors=getComputedStyle(root)
      const dialog=document.querySelector("dialog[open]")
      const tint=dialog?getComputedStyle(dialog,"::backdrop").backgroundColor:undefined
      void rpc("frame",{language:prefs.language,dark:root.dataset.theme==="dark",caption:colorRef(colors.backgroundColor,tint),text:colorRef(colors.color)}).catch(()=>{})
    }
    update()
    system.addEventListener("change",update)
    window.addEventListener("prism:dialog",update)
    return()=>{system.removeEventListener("change",update);window.removeEventListener("prism:dialog",update)}
  },[prefs.theme,prefs.language,dialogVisible])
  return [prefs,(next:Partial<Preferences>)=>{
    if(next.language)document.documentElement.lang=next.language
    save(last=>({...last,...next}))
  }] as const
}

// Windows COLORREF stores red in the low byte. Blend the dialog backdrop into the window chrome.
function colorRef(css:string,tint?:string){
  const channels=(value:string)=>value.match(/[\d.]+/g)?.map(Number)??[]
  const base=channels(css),overlay=tint?channels(tint):[]
  // WebView2 composites the backdrop with 8-bit, premultiplied color channels.
  const alpha=overlay.length===0?0:Math.round((overlay[3]??1)*255)/255
  return [0,1,2].reduce((value,i)=>{
    const channel=Math.round(base[i]*(1-alpha))+Math.round((overlay[i]??0)*alpha)
    return value|(channel<<(8*i))
  },0)
}
function thresholdTokens(p:Preferences,n:number,m?:Model){
  const output=m?.remote?Math.min(m.remote.maxOutput||32768,n-Math.min(4096,Math.floor(n/4)),Math.max(32768,Math.floor(n/2))):Math.max(4096,Math.min(32768,Math.floor(n*.3)))
  const room=n-Math.min(output,Math.floor(n/2))
  return Math.max(1,Math.floor(Math.min(n*(p.threshold/100),room-Math.max(512,Math.min(65536,Math.floor(room*(p.headroom/100)))))))
}
type PreferenceProps={prefs:Preferences,set:(patch:Partial<Preferences>)=>void}
function SendShortcut({prefs,set}:PreferenceProps){
  return <Field icon={Keyboard} label={tr("发送消息")} info={tr("按 Shift + Enter 换行。")}>
    <Choice title={tr("发送消息")} value={prefs.send} set={send=>set({send})} options={{enter:"Enter",ctrl:"Ctrl + Enter"}}/>
  </Field>
}

export function Shortcuts({prefs,set}:PreferenceProps){
  const shortcuts=[[tr("新对话"),"Ctrl + N"],[tr("搜索对话或设置"),"Ctrl + F"],[tr("刷新数据"),"Ctrl + R"],[tr("消息换行"),"Shift + Enter"],[tr("关闭菜单或停止回答"),"Esc"]]
  return <>
    <Group title={tr("消息")}>
      <SendShortcut prefs={prefs} set={set}/>
    </Group>
    <Group title={tr("常用快捷键")}>
      {shortcuts.map(([name,keys])=><div key={keys} className="shortcut-row"><span>{name}</span><kbd>{keys}</kbd></div>)}
    </Group>
  </>
}

export function Appearance({prefs,set}:PreferenceProps){
  return <Group title={tr("界面")}>
    <Field icon={Monitor} label={tr("主题")} info={tr("调整应用窗口的配色。")}>
      <Choice title={tr("主题")} value={prefs.theme} set={theme=>set({theme})} options={{system:tr("跟随系统"),light:tr("浅色"),dark:tr("深色")}}/>
    </Field>
    <Field icon={PanelLeft} label={tr("启动时展开对话列表")} info={tr("下次启动 Prism 时生效。")}>
      <Switch label={tr("启动时展开对话列表")} on={prefs.sidebar} set={sidebar=>set({sidebar})}/>
    </Field>
    <Field icon={Image} label={tr("显示新对话插画")} info={tr("在新对话的输入框上方显示棱镜插画。")}>
      <Switch label={tr("显示新对话插画")} on={prefs.art} set={art=>set({art})}/>
    </Field>
  </Group>
}

export function General({prefs,set,model,limit}:{model?:Model,limit?:number}&PreferenceProps){
  return <>
    <Group title={tr("语言")}>
      <Field icon={Languages} label={tr("界面语言")}>
        <Choice title={tr("界面语言")} value={prefs.language} set={language=>set({language})} options={languageNames}/>
      </Field>
    </Group>
    <Group title={tr("对话")}>
      <SendShortcut prefs={prefs} set={set}/>
      <Field icon={Brain} label={tr("默认思考强度")} info={model?.efforts?.length?tr("仅用于未单独设置过思考强度的模型。当前显示 {0} 支持的档位。",modelName(model)):tr("当前模型未提供可调整的思考档位。")}>
        <Choice title={tr("默认思考强度")} value={effortFor(model,prefs.effort)} disabled={!model?.efforts?.length} set={effort=>set({effort})} options={effortOptions(model)}/>
      </Field>
      <Field icon={Activity} label={tr("显示生成统计")} info={tr("在回复下方显示模型、推理强度、生成速度、词元总数和完成时间。")}>
        <Switch label={tr("显示生成统计")} on={prefs.statistics} set={statistics=>set({statistics})}/>
      </Field>
    </Group>
    <Appearance prefs={prefs} set={set}/>
    <Group title={tr("上下文")} action={<button className="plain" onClick={()=>set({autoCompact:true,threshold:80,headroom:12.5})}>{tr("恢复默认")}</button>}>
      <Field icon={Brain} label={tr("自动压缩早期对话")} info={tr("接近上限时用当前模型生成摘要，保留最近一轮原文。可在用量面板恢复原文。")}>
        <Switch label={tr("自动压缩早期对话")} on={prefs.autoCompact} set={autoCompact=>set({autoCompact})}/>
      </Field>
      {prefs.autoCompact&&<>
        <label className="compaction-row">{tr("触发比例")}<input aria-label={tr("触发比例")} type="range" min="10" max="99" value={prefs.threshold} style={{background:"linear-gradient(90deg,var(--blue) "+(prefs.threshold-10)/89*100+"%,var(--line) 0)"}} onChange={e=>set({threshold:e.target.valueAsNumber})}/><span>{prefs.threshold}%</span></label>
        <label className="compaction-row">{tr("额外预留")}<input aria-label={tr("额外预留")} type="range" min="0" max="50" step=".5" value={prefs.headroom} style={{background:"linear-gradient(90deg,var(--blue) "+prefs.headroom*2+"%,var(--line) 0)"}} onChange={e=>set({headroom:e.target.valueAsNumber})}/><span>{prefs.headroom}%</span></label>
        <div className="compaction-info">{limit?<strong>{tr("当前对话约在 {0} / {1} {2}时触发。",thresholdTokens(prefs,limit,model).toLocaleString(),limit.toLocaleString(),tokenUnit())}</strong>:tr("指定上下文长度后生效。")}
          <div>{tr("先留出回复空间，再从余量中额外预留，可能提前触发。")}{model?.remote?tr("自定义接口按估算用量判断，生成摘要可能计费。"):""}</div></div>
      </>}
    </Group>
    <div className="pref-version">Prism {appVersion}</div>
  </>
}
