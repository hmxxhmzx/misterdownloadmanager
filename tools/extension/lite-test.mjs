// Exercise the packaged Chrome entry point with isolated downloads and native APIs.
import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";
import {createHash} from "node:crypto";
const root = new URL("../../extension/", import.meta.url);
const manifest = JSON.parse(fs.readFileSync(new URL("manifest.json",root)));
assert(!manifest.content_scripts && !manifest.action.default_popup);
assert.deepEqual(manifest.permissions,["downloads","nativeMessaging","cookies","webRequest"]);
const id = createHash("sha256").update(Buffer.from(manifest.key,"base64"))
  .digest("hex").slice(0,32).replace(/./g,c=>String.fromCharCode(97+parseInt(c,16)));
assert(fs.readFileSync(new URL("../crates/ipc/src/extension.rs",root),"utf8").includes(id));
const event = () => ({addListener(fn){this.fire=fn}});
let ok=true;
const messages=[], cancelled=[];
const chrome={
  runtime:{getManifest:()=>manifest,async sendNativeMessage(host,m){
    assert.equal(host,"com.misterdownloadmanager.lite");
    messages.push(m);
    if (ok===null) throw Error("offline");
    return {ok};
  }},
  action:{onClicked:event(),async setBadgeText(){}},
  webRequest:{onBeforeRequest:event(),onBeforeRedirect:event()},
  cookies:{async getAll({url,partitionKey}){
    if(partitionKey)return [];
    const domain=new URL(url).hostname;
    return [{name:"test",value:domain,domain,path:"/",hostOnly:true,secure:true}];
  }},
  downloads:{onDeterminingFilename:event(),async cancel(id){cancelled.push(id)}}
};
vm.runInNewContext(fs.readFileSync(new URL(manifest.background.service_worker,root),"utf8"),
  {chrome,navigator:{userAgent:"Chrome/150"},URL,setTimeout:()=>{}});
const url="https://a.test/download", finalUrl="https://b.test/report";
const download=extra=>new Promise(resolve=>chrome.downloads.onDeterminingFilename.fire({
  id:1,state:"in_progress",url,finalUrl,filename:"report",totalBytes:1,referrer:"https://a.test/",...extra
},resolve));
await download();
assert.deepEqual(cancelled,[1]);
assert.equal(messages[0].chromeDownload,true);
assert.equal(messages[0].cookies,"test=a.test");
assert.equal(messages[0].cookieJar[1].domain,"b.test");
assert.equal(messages[0].finalUrl,finalUrl);
for (ok of [false,null]) await download();
assert.deepEqual(cancelled,[1]);
for(const extra of [{incognito:true},{danger:"file"},{url:"blob:test"},{paused:true}]) await download(extra);
chrome.webRequest.onBeforeRequest.fire({url,method:"POST"});
await download();
assert.equal(messages.length,3);
ok = true;
const via = "https://middle.test/path";
const web = chrome.webRequest;
for (const [from, to] of [[url, via], [via, finalUrl]]) {
  web.onBeforeRequest.fire({url:from, method:"GET", requestId:"chain"});
  web.onBeforeRedirect.fire({url:from, redirectUrl:to, requestId:"chain"});
}
web.onBeforeRequest.fire({url:finalUrl, method:"GET", requestId:"chain"});
await download({id:2});
assert.deepEqual(cancelled,[1,2]);
assert.equal(messages.at(-1).cookieJar.map(c=>c.domain).join(","),"a.test,middle.test,b.test");
assert.equal(messages.at(-1).cookies,"test=a.test");
console.log("Chrome Lite handoff, redirect cookies, exclusions and refusal OK");
