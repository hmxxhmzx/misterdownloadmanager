const assert = require('node:assert/strict');
const crypto = require('node:crypto');
const fs = require('node:fs');
const test = require('node:test');
const manifest = require('../chrome/manifest.json');
const id = crypto.createHash('sha256').update(Buffer.from(manifest.key, 'base64'))
    .digest('hex').slice(0,32).replace(/./g, c => String.fromCharCode(97+parseInt(c,16)));
assert(fs.readFileSync(__dirname + '/../Bridge.cs','utf8').includes('chrome-extension://' + id + '/'));
assert(!manifest.permissions.includes('cookies'));

let change, listener, remember, receive, disconnected, calls, sent, suggestions;
const hello = {op:'hello',stage:'MDM-'+'1'.repeat(32)};
const item = {id:1, state:'in_progress', url:'https://example.org/file?secret=1', filename:'test.bin'};
const size = 1048589;
const tick = () => new Promise(resolve=>setImmediate(resolve));
const clock = global.setTimeout;
global.setTimeout = (...args) => clock(...args).unref();

global.chrome = {
  downloads: {
    onChanged: {addListener:fn=>change=fn, removeListener:()=>change=null},
    onDeterminingFilename: {addListener: fn => listener = fn},
    pause: async () => calls.push('pause'),
    cancel: async () => calls.push('cancel'),
    resume: async () => calls.push('resume'),
    search: async () => [{state:'complete',filename:'test.bin',fileSize:size}]
  },
  webRequest: {onHeadersReceived:{addListener: fn => remember=fn}},
  runtime: {id,connectNative:host => {
    assert.equal(host,'org.mdm.lite');
    calls.push('connect');
    return {
      onMessage:{addListener:f=>receive=f},
      onDisconnect:{addListener:f=>disconnected=f},
      postMessage:m=>{
        sent.push(m);
        if (Array.isArray(m)) queueMicrotask(()=>receive({op:'ack',index:m[0]}));
      },
      disconnect:()=>{}
    };
  }}
};
require('../chrome/worker.js');

function start(extra={}) {
  calls=[]; sent=[]; suggestions=[];
  listener({...item,...extra},s=>suggestions.push(s));
}
function meta(headers={},method='GET') {
  const responseHeaders = Object.entries({'Content-Length': String(size), ...headers})
    .map(([name,value])=>({name,value}));
  remember({url:item.url,method,statusCode:200,responseHeaders});
}
test('private, dangerous, paused and other extension tasks stay in Chrome',()=>{
  for (const extra of [{incognito:true},{byExtensionId:'x'},{paused:true},{danger:'uncommon'},
                      {url:'file:///tmp/a'},{state:'complete'}]) {
    start(extra);
    assert.deepEqual(calls,[]);
    assert.deepEqual(suggestions,[undefined]);
  }
});
test('no signed URL in host messages, missing host leaves Chrome untouched',()=>{
  start();
  assert.deepEqual(sent,[{op:'offer',host:'example.org',name:'test.bin'}]);
  disconnected();
  assert.deepEqual(calls,['connect']);
  assert.deepEqual(suggestions,[undefined]);
});
test('lost host resumes Chrome exactly once, explicit cancel cancels it',async()=>{
  for (const cancel of [false,true]) {
    start();
    await receive(hello);
    assert.deepEqual(calls,['connect','pause']);
    if (cancel) await receive({op:'cancel'});
    disconnected();
    disconnected();
    assert.deepEqual(calls,['connect','pause',cancel?'cancel':'resume']);
    assert.deepEqual(suggestions,[undefined]);
  }
});
test('POST, weak validators, no ranges and encoded downloads reuse the original',async()=>{
  for (const [headers,method] of [[{},'POST'],[{ETag:'W/"abc"'}],
      [{ETag:'"abc"','Accept-Ranges':'none'}],[{ETag:'"abc"','Content-Encoding':'gzip'}]]) {
    meta(headers,method);
    start();
    await receive(hello);
    await receive({op:'save'});
    assert(!sent.some(m=>m.op==='split'));
    assert.equal(sent.at(-1).op,'original');
    assert.equal(suggestions[0].filename,hello.stage+'/test.bin');
    await receive({op:'done'});
    assert.deepEqual(calls,['connect','pause','resume']);
  }
});
test('range mismatch, login HTML, redirect or truncation restores original',async()=>{
  for (const reason of ['etag','html','redirect','short','range']) {
    meta({ETag:'"stable"'});
    start();
    global.fetch = async (url, options)=>{
      assert.equal(options.redirect,'error');
      assert.equal(options.credentials,'include');
      if (reason==='redirect') throw Error('redirected');
      if (reason==='html') return new Response('login');
      const [a,b] = options.headers.Range.slice(6).split('-').map(Number);
      return new Response(Buffer.alloc(b-a+(reason==='short'?0:1)), {status:206,headers:{
        ETag: reason==='etag'?'"changed"':'"stable"',
        'Content-Range': 'bytes '+(reason==='range'?a+1:a)+'-'+b+'/'+size
      }});
    };
    await receive(hello);
    await receive({op:'save'});
    assert(sent.some(m=>m.op==='split'));
    assert(!sent.some(m=>m.op==='finish'));
    assert.equal(sent.at(-1).op,'original');
    assert.deepEqual(calls,['connect','pause','resume']);
    await receive({op:'done'});
  }
});
test('strong Last-Modified supports ranges, no Chrome cancellation before disk commit',async()=>{
  const modified = 'Mon, 01 Jan 2024 10:00:00 GMT';
  meta({'Last-Modified':modified,Date:'Mon, 01 Jan 2024 10:30:00 GMT'});
  start();
  global.fetch = async (url, options)=>{
    assert.equal(options.headers['If-Range'],modified);
    const [a,b] = options.headers.Range.slice(6).split('-').map(Number);
    return new Response(Buffer.alloc(b-a+1), {status:206,headers:{
      'Last-Modified':modified, 'Content-Range':'bytes '+a+'-'+b+'/'+size
    }});
  };
  await receive(hello);
  await receive({op:'save'});
  await tick();
  assert.equal(sent.filter(Array.isArray).length,8);
  assert.equal(sent.at(-1).op,'finish');
  assert.deepEqual(calls,['connect','pause']);
  await receive({op:'done'});
  assert.deepEqual(calls,['connect','pause','cancel']);
});
test('external cancellation interrupts a pending handoff',async()=>{
  start();
  await receive(hello);
  change({id:1,state:{current:'interrupted'}});
  assert.equal(change,null);
  assert.deepEqual(suggestions,[undefined]);
});
test('a small unpausable download can still use the Chrome response',async()=>{
  const before = {...chrome.downloads};
  chrome.downloads.pause = async()=>{throw Error('not pausable')};
  chrome.downloads.search = async()=>[item];
  start();
  await receive(hello);
  chrome.downloads.search = before.search;
  await receive({op:'save'});
  assert.equal(sent.at(-1).op,'original');
  await receive({op:'done'});
  assert.deepEqual(calls,['connect']);
  Object.assign(chrome.downloads,before);
});
