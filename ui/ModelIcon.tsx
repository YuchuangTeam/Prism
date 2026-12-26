import {featureIcons} from "./Icons"
import deepseek from "@lobehub/icons-static-svg/icons/deepseek-color.svg"
import qwen from "@lobehub/icons-static-svg/icons/qwen-color.svg"
import muse from "@lobehub/icons-static-svg/icons/muse-color.svg"
import mistral from "@lobehub/icons-static-svg/icons/mistral-color.svg"
import ling from "@lobehub/icons-static-svg/icons/ling-color.svg"
import hunyuan from "@lobehub/icons-static-svg/icons/hunyuan-color.svg"
import glm from "@lobehub/icons-static-svg/icons/chatglm-color.svg"
import kimi from "@lobehub/icons-static-svg/icons/kimi-color.svg"
import llama from "@lobehub/icons-static-svg/icons/meta-color.svg"
import gemma from "@lobehub/icons-static-svg/icons/gemma-color.svg"
import minimax from "@lobehub/icons-static-svg/icons/minimax-color.svg"
import openai from "@lobehub/icons-static-svg/icons/openai.svg"

// Match the family before the quantization suffix. Never fetch an icon for a local model.
import claude from "@lobehub/icons-static-svg/icons/claude-color.svg"
import gemini from "@lobehub/icons-static-svg/icons/gemini-color.svg"
const brands:[RegExp,string,string][]=[
  [/^(deep[- ]?seek|dsv4)/i,"deepseek",deepseek],
  [/^(qwen|qwq|通义千问)/i,"qwen",qwen],
  [/^(muse[- ]?glimmer|glimmer)/i,"muse",muse],
  [/^(mistral|ministral|mixtral|nemochonk|codestral|devstral|magistral)/i,"mistral",mistral],
  [/^ling(?=[- .0-9]|$)/i,"ling",ling],
  [/^(hy4|hunyuan|混元)/i,"hunyuan",hunyuan],
  [/^(chatglm|glm|zhipu)/i,"glm",glm],
  [/^kimi/i,"kimi",kimi],
  [/^llama/i,"llama",llama],
  [/^gemma/i,"gemma",gemma],
  [/^minimax/i,"minimax",minimax],
  [/^(claude|anthropic)/i,"claude",claude],
  [/^gemini/i,"gemini",gemini],
  [/^(gpt[- ]|openai|o[134]\b)/i,"openai",openai]
]
export function ModelIcon({name,id=""}:{name?:string,id?:string}){
  for(const value of [name,id]){
    if(!value)continue
    const parts=value.split(/[\s/_]+/).reverse()
    const brand=brands.find(([pattern])=>parts.some(part=>pattern.test(part))||pattern.test(value))
    if(brand)return <img className="model-logo" data-brand={brand[1]} src={brand[2]} draggable={false} alt=""/>
  }
  return <featureIcons.models className="model-logo" aria-hidden="true"/>
}
