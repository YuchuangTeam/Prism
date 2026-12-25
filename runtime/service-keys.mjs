import {createHash,timingSafeEqual} from 'node:crypto';

// All public listeners share these verifiers. Only the desktop holds the encrypted keys.
export function serviceKeys(initial){
  let active;
  function replace(digests){
    if(!Array.isArray(digests)||digests.some(d=>typeof d!=='string'||!/^[a-f0-9]{64}$/i.test(d)))
      throw Error('无效的 API 密钥列表。');
    active=digests.map(d=>Buffer.from(d,'hex'));
  }
  function accepts(value){
    if(typeof value!=='string'||value.length<24||value.length>4096)return false;
    const digest=createHash('sha256').update(value).digest();
    return active.some(item=>timingSafeEqual(item,digest));
  }
  replace(initial);
  return {
    replace,
    allows(headers,path){
      const auth=headers.authorization;
      if(typeof auth==='string'&&auth.startsWith('Bearer ')&&accepts(auth.slice(7)))return true;
      return (path==='/v1/messages'||path==='/v1/models')&&accepts(headers['x-api-key']);
    }
  };
}
