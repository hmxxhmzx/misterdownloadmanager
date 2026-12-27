const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const manifest = require('../chrome/manifest.json');
const id = crypto.createHash('sha256').update(Buffer.from(manifest.key, 'base64'))
    .digest('hex').slice(0,32).replace(/./g, c => String.fromCharCode(97+parseInt(c,16)));
assert(fs.readFileSync(__dirname + '/../Bridge.cs','utf8').includes('chrome-extension://' + id + '/'));
let listener, online, calls;
global.chrome = {
  downloads: {
    onCreated: { addListener: fn => listener = fn },
    pause: async () => calls.push('pause'),
    cancel: async () => calls.push('cancel'),
    resume: async () => calls.push('resume')
  },
  runtime: {sendNativeMessage: async (host, payload) => {
    assert.equal(host, 'org.mdm.lite');
    assert.deepEqual(payload, {url:'https://example.org/file',name:'test.bin'});
    if (!online) throw Error();
    return {ok:true};
  }}
};
require('../chrome/worker.js');
(async () => {
  const item = {id:1, state:'in_progress', url:'https://example.org/file', filename:'C:\\Downloads\\test.bin'};
  for (online of [true,false]) {
    calls = [];
    await listener(item);
    assert.deepEqual(calls, ['pause',online?'cancel':'resume']);
  }
  calls = [];
  await listener({...item,incognito:true});
  await listener({...item,url:'blob:test'});
  assert.deepEqual(calls,[]);
  console.log('Chrome handoff, fallback, filters and extension ID OK');
})();
