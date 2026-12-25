import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync, readdirSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {join} from 'node:path';

const root = new URL('../', import.meta.url);
const host = new URL('../third_party/strata-host/', import.meta.url);

test('pinned dependency downloads have HTTPS URLs and SHA-256 hashes', () => {
  const deps = JSON.parse(readFileSync(new URL('tools/dependencies.json', root)));
  for (const name of ['control', 'node']) {
    const dep = deps[name];
    assert.equal(new URL(dep.url).protocol, 'https:');
    assert.match(dep.sha256, /^[a-f0-9]{64}$/);
    assert.match(dep.file, /^[a-z0-9._-]+\.zip$/i);
    assert.ok(dep.version);
  }
});

test('vendored Strata host files match their recorded hashes', () => {
  const hashes = JSON.parse(readFileSync(new URL('sha256.json', host)));
  const files = [];
  function walk(directory) {
    for (const entry of readdirSync(new URL(directory + '/', host), {withFileTypes:true})) {
      const name = join(directory, entry.name).replaceAll('\\', '/');
      if (entry.isDirectory()) walk(name);
      else if (entry.isFile()) files.push(name);
    }
  }
  walk('server');
  assert.deepEqual(files.sort(), Object.keys(hashes).sort());
  for (const name of files) {
    const actual = createHash('sha256').update(readFileSync(new URL(name, host))).digest('hex');
    assert.equal(actual, hashes[name], name);
  }
});
