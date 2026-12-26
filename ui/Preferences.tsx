import {tr,languageNames} from "./i18n"
import {useState,useRef,useEffect,useLayoutEffect,type ReactNode} from "react"
import {ArrowLeft,Monitor,Activity,PanelLeft,Image,ArrowUpRight,Languages,Minimize2,ChartColumnIncreasing,Send,type LucideIcon} from "lucide-react"
import {featureIcons} from "./Icons"
import {SearchField} from "./SearchField"
import {effortFor,effortOptions,modelName,rpc,type Model} from "./bridge"
import {tokenUnit} from "./units"
import {useDialogVisible} from "./Dialog"
import {version as appVersion} from "../package.json"
import {Jobs} from "./ToolSettings"
import {Choice} from "./Choice"
import "./preferences.css"

function navigation(){return {
  settings:[tr("常规"),tr("对话 速度 思考 统计 自动压缩 上下文 预留 语言 简体中文 英文 English Language")],
  shortcuts:[tr("快捷键"),tr("发送 消息 快捷键 键盘 Enter Ctrl 换行 快捷方式")],
  appearance:[tr("外观"),tr("主题 深色 浅色 侧栏 插画 配色 对话列表")],
  tools:[tr("工具与授权"),[tr("权限 每次询问 自动审批 完全访问 网站 信任 默认 工作区 目录 文件"),tr("工具连接"),tr("图片模型"),tr("语音识别"),"MCP MySQL PostgreSQL"].join(" ")],
  voice:[tr("语音"),tr("语速 朗读 声音")],
  experiments:[tr("实验功能"),tr("实时字数")],
  desktop:[tr("电脑操控"),tr("控件 鼠标 键盘 窗口 切换 最小化 最大化")],
  browser:[tr("内置浏览器"),[tr("打开链接 网页 HTTPS"),tr("记录浏览历史"),tr("清理浏览数据"),tr("历史下载记录"),tr("保存位置")].join(" ")],
  ssh:[tr("SSH 服务器"),"OpenSSH "+tr("主机 远程连接")],
  tasks:[tr("任务运行"),[tr("定时与后台任务"),"Cron Webhook",tr("目标驱动执行"),tr("执行轮次"),tr("不限"),
    tr("主输入框"),tr("运行中发送方式"),tr("排队"),tr("立即插话")].join(" ")],
  git:["Git",[tr("仓库 提交 差异"),tr("分支前缀"),tr("始终强制推送"),tr("提交说明指令")].join(" ")],
  trees:["Worktrees",[tr("工作树"),tr("创建前获取上游更新"),tr("自动删除旧 Worktree"),tr("自动删除数量限制")].join(" ")],
  security:[tr("代码安全"),[tr("扫描 密钥"),tr("静态检查"),tr("轻量扫描"),tr("深度扫描")].join(" ")],
  instructions:[tr("自定义指令"),tr("偏好 语言 风格")],
  memory:[tr("记忆"),tr("记忆 个人信息")],
  importData:[tr("数据导入"),"JSON ChatGPT Markdown TXT"],
  network:[tr("联网搜索"),tr("Exa Firecrawl Parallel Tavily TinyFish Bing DuckDuckGo 密钥 自动 搜索服务")],
  models:[tr("模型"),tr("选择 加载 卸载 已安装 显存 量化版本 对话上下文 本地 专家模式 预测草稿 资源 图片识别 自定义 添加模型 OpenAI Anthropic Responses")],
  catalog:[tr("模型库"),tr("下载 模型 目录 位置 安装 来源 量化版本")],
  update:[tr("引擎与更新"),tr("检查更新 控制组件 Strata Engine 版本")],
  service:[tr("本地 API"),tr("服务 端口 访问 连接 地址 密钥 局域网 模型 ID OpenAI Anthropic Responses Chat Completions Messages")],
  archive:[tr("已归档"),tr("对话 会话 项目 工作区 恢复 归档 永久删除")]
} as const}
export type Page=keyof ReturnType<typeof navigation>
export type Panel=Page|"sources"|"search"|"monitor"
const navigationGroups=():[string,Page[]][]=>[
  [tr("偏好设置"),["settings","shortcuts","appearance","voice","importData"]],
  [tr("管理"),["tools","network","tasks","instructions","memory","desktop","browser"]],
  [tr("模型管理"),["models","catalog","update"]],
  [tr("服务与连接"),["service"]],
  [tr("设备与连接"),["ssh"]],
  [tr("编码"),["git","trees","security"]],
  [tr("其他"),["archive","experiments"]]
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
  const match=(key:Page)=>(pages[key][0]+" "+pages[key][1]).toLowerCase().includes(term)
  const visibleGroups=navigationGroups().map(([label,items])=>({label,items:items.filter(match)})).filter(group=>group.items.length)
  const first=visibleGroups[0]?.items[0]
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
            const [name]=pages[key],Icon=featureIcons[key]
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
  return <section className="pref-group">{(title||action)&&<div className="group-head"><h2>{title}</h2>{action}</div>}<div className="pref-card">{children}</div></section>
}
export function Field({icon:Icon,label,info,children}:{icon?:LucideIcon,label:ReactNode,info?:ReactNode,children?:ReactNode}){
  return <div className="pref-field">
    {Icon&&<span className="pref-icon"><Icon/></span>}
    <div className="grow"><div className="field-name">{label}</div>{info&&<small>{info}</small>}</div>
    {children}
  </div>
}
export function Switch({label,on,set,disabled}:{label:string,on:boolean,set:(on:boolean)=>void,disabled?:boolean}){
  return <button type="button" className="pref-switch" aria-label={label} role="switch" aria-checked={on} disabled={disabled} onClick={()=>set(!on)}><span/></button>
}
const defaults={language:"zh-CN",theme:"system",lastModel:"",effort:"default",effortByModel:{} as Record<string,string>,goalRounds:20,
  branchPrefix:"prism/",forceWithLease:false,commitGuidance:"",fetchFirst:false,cleanupTrees:true,treeLimit:15,
  staticCheck:false,lightScan:false,deepScan:false,
  voice:"",voiceRate:0,autoSpeak:false,liveCount:false,send:"enter",duringRun:"queue",statistics:true,art:true,sidebar:true,autoCompact:true,threshold:90}
export type Preferences=typeof defaults
const key="prism.preferences.v1"
export function readPreferences():Preferences {
  let prefs={...defaults}
  try{
    const {headroom,...saved}=JSON.parse(localStorage.getItem(key)||"{}")
    // v0.3.28 stored both defaults on first launch. Migrate that pair once.
    if(saved.threshold===80&&headroom===12.5)delete saved.threshold
    prefs={...defaults,...saved}
  }catch{}
  if(!Number.isInteger(prefs.threshold)||prefs.threshold<10||prefs.threshold>99)prefs.threshold=defaults.threshold
  if(typeof prefs.autoCompact!=="boolean")prefs.autoCompact=defaults.autoCompact
  prefs.language=prefs.language==="en"?"en":"zh-CN"
  if(![5,10,15,20,30,50].includes(prefs.treeLimit))prefs.treeLimit=15
  for(const key of ["forceWithLease","fetchFirst","cleanupTrees","staticCheck","lightScan","deepScan"] as const)
    if(typeof prefs[key]!=="boolean")prefs[key]=defaults[key]
  for(const key of ["branchPrefix","commitGuidance"] as const)if(typeof prefs[key]!=="string")prefs[key]=defaults[key]
  prefs.duringRun=prefs.duringRun==="interrupt"?"interrupt":"queue"
  if(!Number.isSafeInteger(prefs.goalRounds)||prefs.goalRounds<0)prefs.goalRounds=defaults.goalRounds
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
export function thresholdTokens(p:Preferences,n:number){
  return Math.ceil(n*p.threshold/100)
}
type PreferenceProps={prefs:Preferences,set:(patch:Partial<Preferences>)=>void}
export function TaskSettings({prefs,set}:PreferenceProps){
  return <>
    <Group title={tr("主输入框")}>
      <Field icon={Send} label={tr("运行中发送方式")} info={tr("排队消息在整轮回复结束后发送。立即插话会先显示消息，等当前思考、工具调用或输出完成后，在本轮优先发送。")}>
        <div className="task-setting">
          <Choice title={tr("运行中发送方式")} value={prefs.duringRun} set={duringRun=>set({duringRun})}
            options={{queue:tr("排队"),interrupt:tr("立即插话")}}/>
        </div>
      </Field>
    </Group>
    <GoalSettings prefs={prefs} set={set}/>
    <Jobs/>
  </>
}
function GoalSettings({prefs,set}:PreferenceProps){
  const [custom,write]=useState<string>()
  const limit=prefs.goalRounds
  const options:Record<string,string>={5:"5",10:"10",20:"20",50:"50",100:"100",custom:tr("自定义"),unlimited:tr("不限")}
  if(limit)options[limit]=String(limit)
  const valid=Number.isSafeInteger(Number(custom))&&Number(custom)>0
  function commit(){
    if(valid)set({goalRounds:Number(custom)})
    write(undefined)
  }
  return <Group title={tr("任务流")}>
    <Field icon={ChartColumnIncreasing} label={tr("目标驱动执行")} info={tr("模型每完成一次完整回复计一轮，工具调用和进度核对不计轮次。达到上限时暂停。仅对新目标生效。")}>
      <div className="task-setting">
        {custom===undefined?<Choice title={tr("目标驱动执行")} value={limit?String(limit):"unlimited"} options={options}
          set={value=>value==="custom"?write(String(limit||defaults.goalRounds)):set({goalRounds:value==="unlimited"?0:Number(value)})}/>:
          <input autoFocus type="number" min={1} step={1} required value={custom} aria-label={tr("自定义轮次")} aria-invalid={!valid}
            title={tr("请输入正整数")} onFocus={e=>e.target.select()} onChange={e=>write(e.target.value)} onBlur={commit}
            onKeyDown={e=>{
              if(e.nativeEvent.isComposing)return
              if(e.key==="Enter"){e.preventDefault();if(valid)commit();else e.currentTarget.reportValidity()}
              if(e.key==="Escape"){e.preventDefault();e.stopPropagation();write(undefined)}
            }}/>}
      </div>
    </Field>
  </Group>
}
function SendShortcut({prefs,set}:PreferenceProps){
  return <Field icon={featureIcons.shortcuts} label={tr("发送消息")} info={tr("按 Shift + Enter 换行。")}>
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
      <Field icon={featureIcons.reasoning} label={tr("默认思考强度")} info={model?.efforts?.length?tr("仅用于未单独设置过思考强度的模型。当前显示 {0} 支持的档位。",modelName(model)):tr("当前模型未提供可调整的思考档位。")}>
        <Choice title={tr("默认思考强度")} value={effortFor(model,prefs.effort)} disabled={!model?.efforts?.length} set={effort=>set({effort})} options={effortOptions(model)}/>
      </Field>
      <Field icon={Activity} label={tr("显示生成统计")} info={tr("在回复下方显示模型、推理强度、生成速度、词元总数和完成时间。")}>
        <Switch label={tr("显示生成统计")} on={prefs.statistics} set={statistics=>set({statistics})}/>
      </Field>
    </Group>
    <Appearance prefs={prefs} set={set}/>
    <Group title={tr("上下文")} action={<button className="plain" onClick={()=>set({autoCompact:defaults.autoCompact,threshold:defaults.threshold})}>{tr("恢复默认")}</button>}>
      <Field icon={Minimize2} label={tr("自动压缩早期对话")} info={tr("接近上限时用当前模型生成摘要，保留最近一轮原文。可在用量面板恢复原文。")}>
        <Switch label={tr("自动压缩早期对话")} on={prefs.autoCompact} set={autoCompact=>set({autoCompact})}/>
      </Field>
      {prefs.autoCompact&&<>
        <label className="compaction-row">{tr("自动压缩触发比例")}<input aria-label={tr("自动压缩触发比例")} type="range" min="10" max="99" value={prefs.threshold} style={{background:"linear-gradient(90deg,var(--blue) "+(prefs.threshold-10)/89*100+"%,var(--line) 0)"}} onChange={e=>set({threshold:e.target.valueAsNumber})}/><span>{prefs.threshold}%</span></label>
        <div className="compaction-info">{limit?<strong>{tr("输入达到 {0} / {1} {2}时触发。",thresholdTokens(prefs,limit).toLocaleString(),limit.toLocaleString(),tokenUnit())}</strong>:tr("指定上下文长度后生效。")}
          <div>{tr("每次请求前检查输入用量，包括工具返回后的请求。")}{model?.remote?tr("自定义接口按估算用量判断，生成摘要可能计费。"):""}</div></div>
      </>}
    </Group>
    <div className="pref-version">Prism {appVersion}</div>
  </>
}
