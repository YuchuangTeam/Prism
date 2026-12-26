import {tr} from "./i18n"
import {ask,reportError} from "./Dialog"
export type AccessMode="full"|"auto"|"ask"
export type ServiceKey={id:string,name:string,suffix:string,enabled:boolean}
export type WorkspaceDetails={icon:string,color:string,folders:string[]}
export type SidebarItem={name?:string,pinned:boolean,archived:boolean,details?:WorkspaceDetails,created?:number,updated?:number}
export type RemoteModel={
  id:string,baseUrl:string,protocol:"chat"|"responses"|"messages",modelId:string,context:number,maxOutput:number,
  displayName?:string,contexts?:number[],defaultContext?:number,
  vision:boolean,mode:"default"|"toggle"|"effort"|"deepseek",efforts:string[]
}
export const protocols={chat:"Chat Completions",responses:"Responses",messages:"Messages"}
export type Config = {
  serviceKeys:ServiceKey[],
  remotes?:RemoteModel[],
  search:{limit:number,keyless:string[],keyed:string[],pages:string[]},
  projects:Record<string,SidebarItem>,labels:Record<string,SidebarItem>,
  defaultAccess:AccessMode,access:Record<string,AccessMode>,
  port:number,lan:boolean,builtInBrowser:boolean,computerUse:boolean,browser:{recordHistory:boolean,downloadFolder:string,askDownload:boolean},keys:string[],siteRules:Record<string,string>
}
export type Tuning=Record<string,string|number|boolean|null>
export type Model = {tuning?:Tuning,id:string,name:string,ready:boolean,custom?:boolean,gb:number,context:number,contexts?:number[],
  draft?:{name:string,enabled:boolean,ready:boolean,bytes?:number},
  remote?:RemoteModel,alias?:boolean,efforts?:string[],sharedBytes?:number,removableGb?:number|null,
  family?:string,version?:string,displayName?:string,label?:string}
// A saved edit may outlive a model capability or a second graphics card.
// Keep it stored, but never send it to a build that no longer has the field.
export function supportedTuning(model:Model|undefined,edits?:Tuning):Tuning{
  const fields=model?.tuning
  return fields&&edits?Object.fromEntries(Object.entries(edits).filter(([k])=>Object.hasOwn(fields,k))):{}
}
export type Instance = {id:string,model:string,api:string,context:number,status:string,vision:boolean,error:string}
export type Variant={id:string,name:string,gb?:number,installed:boolean,fit?:string,memory?:number,
  credit?:string,about?:string,offered?:boolean,local?:boolean,remaining?:number}
export type Family = {id:string,name:string,variants:Variant[]}
export type ComponentUpdate = {
  id:string,family?:string,title?:string,folder?:string,state:string,installed:string,offered:string,size:number,
  phase?:string,percent?:number
}
export type Status = {hardware?:{ram:number,free:number,gpus:{name:string,index?:number,free:number,total:number}[]},engine:string,control:string,controlRestart?:boolean,folder:string,catalog:Family[],error:string,checking:boolean,
  service:{urls:string[],error:string,active:number}, models:Model[],instances:Instance[],jobs:{id:string,kind:string,state:string,summary:string,error:string,model:string,skippedDraft?:string,updates?:ComponentUpdate[]}[]}
export type FileItem = {name:string,text:string,jpeg?:string}
export type Step = {id:string,name:string,provider?:string,input:string,info:string,state:string,token?:string,host?:string,onceOnly?:boolean,hits?:{title:string,url:string,snippet:string}[]}
export type TokenUsage = {model:string,threshold?:number,limit:number,input:number,output:number,used:number,cached?:number,omitted?:number,estimated?:boolean}
export type Question={prompt:string,options:string[],multiple?:boolean}
export type Goal={
  text:string,state:"saved"|"running"|"waiting"|"paused"|"complete"|"ended",rounds:number,note?:string,reason?:string,
  startedAt?:number,elapsedMs?:number,messageIndex?:number,revised?:boolean,maxRounds?:number,roundBatch?:number
}
export type Stats = {completedRound?:number,question?:Question,review?:{decision:"continue"|"complete"|"ask"|"blocked",note:string},context?:TokenUsage,summaryCount?:number,generated:number,prompt:number,total?:number,estimatedTotal?:boolean,rate:number,finish:string}
export type Part = {kind:"tool",step:Step}|{kind:"text",turn:number,text:string,reason:string}|{kind:"steer",message:Queued}
export type ContextChange={kind:"automatic"|"manual"|"restored"|"legacy",count:number,at?:number,part?:number,input?:number,threshold?:number,estimated?:boolean}
export type Message = {contextChanges?:ContextChange[],goalRound?:number,questionClosed?:boolean,role:"assistant"|"user",text:string,files?:FileItem[],model?:string,modelId?:string,effort?:string,parts?:Part[],stats?:Stats,elapsedMs?:number,completedAt?:number,stopped?:boolean,error?:string,working?:boolean}
export type Entry = {id:string,title:string,updated:number,projectId?:string}
export type Queued = {id:string,text:string,files:FileItem[]}
export type Chat = Entry & {goal?:Goal,summary?:{count:number,text:string,messageIndex?:number},queue?:Queued[],messages:Message[],effort:string,model:string,contextLimit?:number}
export type Events = {steered:string,context:TokenUsage,goalRoundCompleted:number,reviewing:boolean,compressing:boolean,summarized:{count:number,text:string,input?:number,threshold?:number,estimated?:boolean},delta:{text:string,reason:string,turn:number},settings:Config,tool:Step}
type Event = {[K in keyof Events]: {kind:K,value:Events[K]}}[keyof Events]
type Wait = {ok:(x:any)=>void,fail:(e:Error)=>void,event?:(e:Event)=>void}
type Bridge = {postMessage:(message:unknown)=>void,addEventListener:(event:"message",cb:(msg:MessageEvent)=>void)=>void}
const bridge=(window as typeof window & {chrome?:{webview:Bridge}}).chrome?.webview
const callbacks=new Map<string,Wait>()
bridge?.addEventListener("message",({data:d})=>{
  if(d.kind==="tray"){
    window.dispatchEvent(new CustomEvent("prism:tray",{detail:d.name}))
    return
  }
  if(d.kind==="quitRequest"){
    void ask({title:tr("退出 Prism？"),description:tr("退出将中断当前回答、卸载模型并停止本地 API 服务。"),confirm:tr("退出")})
      .then(accepted=>rpc("quitDecision",{token:d.token,accepted})).catch(reportError)
    return
  }
  const cb=callbacks.get(d.id)
  if(!cb)return
  if(d.kind){cb.event?.(d);return}
  callbacks.delete(d.id)
  if(d.error)cb.fail(new Error(d.error));else cb.ok(d.result)
})
export function rpc<T=void>(method:string,data:unknown={},event?:(e:Event)=>void){
  return new Promise<T>((ok,fail)=>{
    if(!bridge)throw new Error(tr("请从 Windows 版 Prism 打开。"))
    const id=crypto.randomUUID()
    callbacks.set(id,{ok,fail,event})
    try{bridge.postMessage({method,id,data})}
    catch(e){callbacks.delete(id);fail(e)}
  })
}
export const names:Record<string,string>={
  get web_search(){return tr("联网搜索")},
  get web_fetch(){return tr("读取网页")},
  get get_current_time(){return tr("当前时间")},
  get calculate(){return tr("数学计算")},
  get workspace_list(){return tr("列出工作区目录")},
  get workspace_read(){return tr("读取工作区文件")},
  get workspace_write(){return tr("新建工作区文件")},
  get workspace_edit(){return tr("编辑工作区文件")},
  get workspace_glob(){return tr("查找工作区文件")},
  get workspace_grep(){return tr("搜索文件内容")},
  get document_read(){return tr("读取文档或图片")},
  get image_resize(){return tr("调整图片尺寸")},
  get skill_read(){return tr("读取技能")},
  get table_read(){return tr("读取表格")},
  get sqlite_query(){return tr("查询 SQLite")},
  get shell(){return tr("执行命令")},
  get python(){return tr("运行 Python")},
  get read_output(){return tr("继续读取工具输出")},
  get http_request(){return tr("发送网络请求")},
  get date_math(){return tr("日期计算")},
  get convert_units(){return tr("单位换算")},
  get todo_write(){return tr("更新任务清单")},
  get todo_read(){return tr("查看任务清单")},
  get task(){return tr("分析子任务")},
  get workspace_delete(){return tr("删除工作区文件")},
  get workspace_move(){return tr("移动或重命名文件")},
  get git_read(){return tr("查看 Git 仓库")},
  get git_stage(){return tr("暂存文件")},
  get git_branch(){return tr("切换或创建分支")},
  get git_commit(){return tr("提交暂存更改")},
  get memory_save(){return tr("保存或更新记忆")},
  get skill_discover(){return tr("发现项目技能")},
  get skill_run(){return tr("执行项目技能")},
  get sandbox(){return tr("运行 JavaScript 沙箱")},
  get mcp_list(){return tr("查看 MCP 工具")},
  get mcp_call(){return tr("调用 MCP 工具")},
  get image_generate(){return tr("生成图片")},
  get image_edit(){return tr("编辑图片")},
  get video_analyze(){return tr("分析视频")},
  get audio_transcribe(){return tr("音频转文字")},
  get mysql_query(){return tr("查询 MySQL")},
  get postgres_query(){return tr("查询 PostgreSQL")},
  get schedule_create(){return tr("创建定时任务")},
  get schedule_manage(){return tr("管理定时任务")},
  get background_start(){return tr("启动后台任务")},
  get background_manage(){return tr("管理后台任务")},
  get memory_search(){return tr("检索已保存的记忆")},
  get computer_screenshot(){return tr("截取主屏幕")},
  get computer_browser(){return tr("操作内置浏览器")},
  get geocode(){return tr("查询地点坐标")},
  get media_read(){return tr("读取音视频")},
  get computer_tree(){return tr("读取窗口控件")},
  get computer_click(){return tr("点击控件")},
  get computer_type(){return tr("输入文本")},
  get computer_key(){return tr("按下快捷键")},
  get computer_scroll(){return tr("滚动窗口")},
  get computer_pointer(){return tr("操作鼠标")},
  get computer_window(){return tr("管理窗口")},
  get computer_wait(){return tr("等待界面更新")}
}
export const providers:Record<string,string>={bing:"Bing",duckduckgo:"DuckDuckGo",exa:"Exa",tavily:"Tavily",firecrawl:"Firecrawl",parallel:"Parallel",tinyfish:"TinyFish"}
export const efforts:Record<string,string>={
  get default(){return tr("模型默认")},
  get off(){return tr("关闭")},
  get on(){return tr("开启")},
  get minimal(){return tr("最低")},
  get low(){return tr("低")},
  get medium(){return tr("中")},
  get high(){return tr("高")},
  get xhigh(){return tr("极高")},
  get max(){return tr("最大")}
}
export const effortLabel=(key:string)=>key==="default"?tr("默认"):efforts[key]||key
export const effortFor=(model:Model|undefined,key:string)=>model?.efforts?.includes(key)?key:"default"
export function effortOptions(model?:Model){
  return Object.fromEntries(["default",...model?.efforts||[]].map(key=>[key,efforts[key]]))
}
export function modelName(model?:Model,fallback=""){
  return model?.displayName||model?.name||model?.id||fallback||tr("选择模型")
}
export const contextSize=(n:number)=>n===1048576?"1M":n%1024===0?n/1024+"K":n.toLocaleString(document.documentElement.lang)
export const fresh=(model=""):Chat=>({id:crypto.randomUUID(),title:tr("新对话"),updated:Date.now(),model,effort:"default",messages:[]})
