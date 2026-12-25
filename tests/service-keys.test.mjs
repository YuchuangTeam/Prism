import {test} from 'node:test';
import assert from 'node:assert/strict';
import {createHash,randomBytes} from 'node:crypto';
import {serviceKeys} from '../runtime/service-keys.mjs';

const make=()=>randomBytes(32).toString('hex');
const hash=value=>createHash('sha256').update(value).digest('hex').toUpperCase();
const bearer=value=>({authorization:'Bearer '+value});
const header=value=>({'x-api-key':value});

test('service keys work across both protocols and disabling the last one denies all requests',()=>{
  const a=make(),b=make();
  const keys=serviceKeys([hash(a),hash(b)]);
  for(const value of [a,b]){
    for(const endpoint of ['chat/completions','responses','messages','models']){
      assert.ok(keys.allows(bearer(value),'/v1/'+endpoint));
      assert.equal(keys.allows(header(value),'/v1/'+endpoint),['messages','models'].includes(endpoint));
    }
  }
  for(const headers of [{},header(make()),bearer(''),bearer(hash(a)),{authorization:a}]){
    assert.equal(keys.allows(headers,'/v1/models'),false);
  }
  keys.replace([hash(b)]);
  assert.equal(keys.allows(header(a),'/v1/messages'),false);
  assert.equal(keys.allows(bearer(a),'/v1/responses'),false);
  assert.ok(keys.allows(bearer(b),'/v1/chat/completions'));
  assert.throws(()=>keys.replace([hash(a),null]));
  assert.throws(()=>keys.replace(undefined));
  assert.ok(keys.allows(header(b),'/v1/messages'));
  assert.equal(keys.allows(bearer(a),'/v1/models'),false);
  keys.replace([]);
  assert.equal(keys.allows(header(b),'/v1/messages'),false);
  assert.equal(keys.allows(bearer(b),'/v1/models'),false);
  keys.replace([hash(a)]);
  assert.ok(keys.allows(header(a),'/v1/models'));
});
