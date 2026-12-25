export const english=()=>/^en(?:-|$)/i.test(document.documentElement.lang)
export const tokenUnit=(count?:number|null)=>english()?(count===1?"token":"tokens"):"词元"
export const speedUnit=()=>english()?"tok/s":"词元/秒"
