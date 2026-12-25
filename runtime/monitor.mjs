// Only numerical counters and display names cross the private dashboard endpoint.
// Paths, command lines, keys, request bodies and MCP configuration stay in the host.
import {detect} from './host/server/hardware.mjs';
import {readGpuTelemetry} from './host/server/device-probes.mjs';
import {createSystemSampler,stopSystemTelemetry} from './host/server/system-telemetry.mjs';
import {stopWindowsGpu} from './host/server/windows-gpu.mjs';
import {originalDashboard} from './host/server/monitor-dashboard.mjs';
import {addEnergy,energyWh,meteredPowerW,reportedPowerW} from './host/server/energy-meter.mjs';

const sampleSystem=createSystemSampler();
let hardware,reading,release,hostPower=null,hostTime=0,hasPower=false;
const number=v=>Number.isFinite(v)?v:null;
const counters=(data,fields)=>Object.fromEntries(fields.split(' ').map(key=>[key,number(data?.[key])]));
const measure=setInterval(()=>{
  const now=Date.now(), watts=meteredPowerW(now-hostTime<6000?hostPower:null,now);
  if(watts!=null)hasPower=true;
  addEnergy(watts,now);
},1000);
measure.unref();

function releaseCounters(){
  stopSystemTelemetry();stopWindowsGpu();
}
export function close(){
  clearTimeout(release);clearInterval(measure);releaseCounters();
}
async function sample(){
  hardware??=await detect();
  const [devices,system]=await Promise.all([
    readGpuTelemetry(hardware.gpus,{transfer:true}).catch(()=>[]),
    sampleSystem(hardware.processors||[]).catch(()=>({}))
  ]);
  hostTime=Date.now();hostPower=reportedPowerW(devices);
  clearTimeout(release);
  release=setTimeout(releaseCounters,15000);release.unref();
  return {devices,system};
}
function request(row){
  return {at:row.at,state:row.state,finishReason:row.finishReason,
    ...counters(row,'tokensIn tokensOut cachedTokens tps promptTps hitRate durationMs')};
}
export async function dashboard(native,active,recent){
  reading??=sample().finally(()=>{reading=null});
  const {devices,system}=await reading;
  const {instances,jobs}=native.state();
  const engine=instances.find(i=>i.status==='ready')||instances[0];
  const raw=engine?.metrics;
  const loading=jobs.find(j=>j.state==='running'&&j.kind==='load');
  const fallback={hardware:{...system,gpus:devices},context:{maxTokens:engine?.context},totals:{}};
  const data=raw?.engine&&raw.live?originalDashboard({...raw,requests:raw.requests?.slice(0,30)},hardware,fallback):fallback;
  const hw=data.hardware;
  const gpus=hardware.gpus.map((gpu,index)=>{
    const id=gpu.id??(gpu.vendor+':'+gpu.index);
    const reading=hw.gpus.find(g=>g.id===id)??devices.find(g=>g.id===id);
    return {index:gpu.index??index,name:gpu.name,total:number(gpu.vramGb),assigned:engine?.gpus?.map(String).includes(String(gpu.index))||false,
      ...counters(reading,'utilizationPct memoryUsedGb temperatureC powerW powerLimitW pcieGen pcieGenMax pcieWidth pcieRxMbs fanPct clockMhz')};
  });
  const phase=loading||engine?.status==='loading'?'loading':!engine?'unloaded':engine.status!=='ready'?engine.status:
    active.size&&(!data.phase||data.phase==='idle')?'generating':data.phase||'idle';
  const measured=data.requests?.length?data.requests:recent.filter(r=>r.instanceId===engine?.id);
  const cache=data.conversationCache;
  const history=data.history?.slice(-60).map(s=>counters(s,'t outputTps promptTps gpuLoad vramUsedGb gpuTempC powerW pcieRxMbs cpuLoad ramUsedGb diskReadGbs'));
  return {
    at:Date.now(),phase,model:engine?.model||loading?.model||'',instance:engine?.id,
    ...counters(data,'outputTps promptTps'),progress:number(loading?.progress?.percent),
    running:Math.max(active.size,data.queue?.running||0),waiting:data.queue?.waiting||0,
    prompt:counters(data.prompt,'done total pct'),generation:counters(data.generation,'done total'),
    context:counters(data.context,'usedTokens maxTokens'),history:history||[],
    expert:data.expertCache?.source==='engine'?counters(data.expertCache,'used total memoryGb'):null,
    gpus,energyWh:hasPower?energyWh():null,
    cpu:{name:hardware.cpu.model,...counters(hardware.cpu,'cores threads')},
    system:{...counters(hw,'cpuLoad ramUsedGb ramTotalGb'),
      diskReadGbs:number(hw.diskReadGbs??system.diskReadGbs),diskWriteMbs:number(hw.diskWriteMbs??system.diskWriteMbs)},
    totals:counters(data.totals,'requests tokensIn tokensOut cachedTokens'),
    cache:cache?counters(cache,'parked slots memoryGb budgetGb parks restores evictions requests requestsReused lastPrompt lastReused'):null,
    requests:measured.slice(0,30).map(request)
  };
}
