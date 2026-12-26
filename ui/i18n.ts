import {createContext} from "react"
import {english} from "./units"
import en from "./en.json"

// Only interface strings are translated. User content and model output never enter the lookup.
export const languageNames={"zh-CN":"简体中文",en:"English"}
export const LanguageContext=createContext("zh-CN")
export function tr(key:keyof typeof en,...args:(string|number)[]):string{
  const value=english()?en[key]:key
  return args.length?value.replace(/\{(\d+)\}/g,(_,i)=>String(args[+i])):value
}
export function deletionWarning(){
  return tr("本地模型将保持加载，引擎内存中可能暂时保留对话缓存。")
}
