import {tr} from "./i18n"
import {ask,reportError} from "./Dialog"
export type Rule = "ask"|"allow"|"deny"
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
  access:Record<string,AccessMode>,
  port:number,lan:boolean,keys:string[],rules:Record<string,Rule>,
  overrides:Record<string,Record<string,Rule>>,siteRules:Record<string,Rule>
}
export type Tuning=Record<string,string|number|boolean|null>
export type Model = {tuning?:Tuning,id:string,name:string,ready:boolean,custom?:boolean,gb:number,context:number,contexts?:number[],
  remote?:RemoteModel,alias?:boolean,efforts?:string[],sharedBytes?:number,removableGb?:number|null,
  family?:string,version?:string,displayName?:string,label?:string}
export type Instance = {id:string,model:string,api:string,context:number,status:string,vision:boolean,error:string}
export type Variant={id:string,name:string,gb?:number,installed:boolean,fit?:string,memory?:number,
  credit?:string,about?:string,offered?:boolean,local?:boolean,remaining?:number}
export type Family = {id:string,name:string,variants:Variant[]}
export type Status = {hardware?:{ram:number,free:number,gpus:{name:string,index?:number,free:number,total:number}[]},engine:string,control:string,folder:string,catalog:Family[],error:string,checking:boolean,
  service:{urls:string[],error:string,active:number}, models:Model[],instances:Instance[],jobs:{id:string,kind:string,state:string,summary:string,error:string,model:string}[]}
export type FileItem = {name:string,text:string,jpeg?:string}
export type Step = {id:string,name:string,provider?:string,input:string,info:string,state:string,token?:string,host?:string,onceOnly?:boolean,hits?:{title:string,url:string,snippet:string}[]}
export type TokenUsage = {model:string,limit:number,input:number,output:number,used:number,cached?:number,omitted?:number,estimated?:boolean}
export type Stats = {context?:TokenUsage,summaryCount?:number,generated:number,prompt:number,total?:number,estimatedTotal?:boolean,rate:number,finish:string}
export type Part = {kind:"tool",step:Step}|{kind:"text",turn:number,text:string,reason:string}
export type Message = {role:"assistant"|"user",text:string,files?:FileItem[],model?:string,modelId?:string,effort?:string,parts?:Part[],stats?:Stats,elapsedMs?:number,completedAt?:number,stopped?:boolean,error?:string,working?:boolean}
export type Entry = {id:string,title:string,updated:number,projectId?:string}
export type Queued = {id:string,text:string,files:FileItem[]}
export type Chat = Entry & {summary?:{count:number,text:string},queue?:Queued[],messages:Message[],effort:string,model:string,contextLimit?:number}
export type Events = {compressing:boolean,summarized:{count:number,text:string},delta:{text:string,reason:string,turn:number},settings:Config,tool:Step}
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
  get get_current_time(){return tr("本地时间")},
  get calculate(){return tr("数学计算")}
}
export const rules:Record<Rule,string>={
  get ask(){return tr("询问")},
  get allow(){return tr("允许")},
  get deny(){return tr("禁用")}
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
