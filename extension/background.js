// Mister Download Manager, Chrome edition. GPL-3.0-or-later.
// Only actual download events initiate a handoff. The Rust engine owns transfer.
const ext = chrome;
const HOST = "com.misterdownloadmanager.lite";
const VERSION = ext.runtime.getManifest().version;
const BRANDS = (navigator.userAgentData?.brands || []).map(b => b.brand);
const APP_NAME = "Google Chrome";

function stamped(message) {
  const brands = [...BRANDS, APP_NAME];
  const sent = { ...message, userAgent: navigator.userAgent, brands, v: VERSION };
  return JSON.parse(JSON.stringify(sent, (_, v) => (typeof v === "string" ? v.replace(/\p{Surrogate}/gu, "") : v)));
}


async function native(message) {
  const sent = stamped(message);
  try {
    const reply = await ext.runtime.sendNativeMessage(HOST, sent);
    ext.action.setBadgeText({ text: reply?.ok ? "" : "!" }).catch(()=>{});
    return reply;
  } catch {
    ext.action.setBadgeText({text:"!"}).catch(()=>{});
    return null;
  }
}

// Record method and redirect metadata briefly, never form bodies or arbitrary
// page resources. A form which cannot be safely replayed stays in Chrome.
const loads = {urls:["http://*/*","https://*/*"],types:["main_frame","sub_frame","other"]};
const methods = new Map();
const redirected = new Map();
function recent(map, key) {
  const value = map.get(key);
  return value && Date.now() - value.at < 120000 ? value : null;
}
function remember(map, key, value) {
  if (map.size >= 128) map.delete(map.keys().next().value);
  const record = {...value, at:Date.now()};
  map.set(key,record);
  setTimeout(() => { if (map.get(key) === record) map.delete(key); },120000);
}
ext.webRequest.onBeforeRequest.addListener(d => {
  if (d.incognito) return;
  if (recent(redirected,d.url)?.id !== d.requestId) redirected.delete(d.url);
  remember(methods,d.url,{method:d.method});
},loads);
ext.webRequest.onBeforeRedirect.addListener(d => {
  if (d.incognito) return;
  const before = recent(redirected,d.url);
  const hops = before ? [...before.hops,d.url].slice(-10) : [];
  remember(redirected,d.redirectUrl,{id:d.requestId,from:before?.from || d.url,hops});
},loads);

async function cookiesFor(url, { incognito, storeId }) {
  try {
    const query = storeId ? { url, storeId } : incognito ? { url, storeId: "1" } : { url };
    return (await ext.cookies.getAll(query)) || [];
  } catch {
    return [];
  }
}

function header(list) {
  return list.map((c) => `${c.name}=${c.value}`).join("; ");
}

// A cookie as the app keeps it (`mdm_ipc::BrowserCookie`): with its domain, path and flags, so
// MDM sends it to the hosts it belongs to only.
function jarCookie(c) {
  return {
    name: c.name,
    value: c.value,
    domain: c.domain,
    hostOnly: Boolean(c.hostOnly),
    path: c.path || "/",
    secure: Boolean(c.secure),
    ...(typeof c.expirationDate === "number" ? { expirationDate: c.expirationDate } : {}),
  };
}

// `address` is on the site `site` ("https://example.com", a partition's `topLevelSite`): the
// same scheme, and its host or one under it.
function onSite(address, site) {
  try {
    const a = new URL(address);
    const s = new URL(site);
    const host = a.hostname.toLowerCase();
    const top = s.hostname.toLowerCase();
    return Boolean(top) && a.protocol === s.protocol && (host === top || host.endsWith(`.${top}`));
  } catch {
    return false;
  }
}

// The partitioned cookies (CHIPS) of `url` the browser sends it from one of `pages` (the page the
// download started on, or the address itself when the browser goes there): `cookies.getAll`
// without a partition key lists none of them. All partitions are asked (`partitionKey: {}`),
// and only those pages' kept: another site's partition is that site's. A browser that keeps no
// partitioned cookies (Safari, Chromium before 119) refuses the key: none.
async function partitionedFor(url, ctx, pages) {
  const { incognito, storeId } = ctx;
  const store = storeId ? { storeId } : incognito ? { storeId: "1" } : {};
  let all;
  try {
    all = (await ext.cookies.getAll({ url, ...store, partitionKey: {} })) || [];
  } catch {
    return [];
  }
  return all.filter((c) => {
    const site = c.partitionKey && c.partitionKey.topLevelSite;
    return typeof site === "string" && site && pages.some((p) => onSite(p, site));
  });
}

// Most cookies a download hands over (#1540), and most hosts asked for theirs: a long redirect
// chain's stay well within a message.
const JAR_MAX = 400;
const JAR_HOSTS_MAX = 12;

// A file's cookies (#1540): the header for its address (`cookies`, as before), and every cookie
// of each host its download went through in the browser (`urls`: its address, the redirects,
// where it ended), partitioned ones of its page included and those the browser sent each of
// these addresses (`cookieJar`), each with its domain: the app sends each to the hosts it
// belongs to, never one host's to another. Each cookie once.
async function fileCookies(urls, ctx, pages) {
  const web = [...new Set(urls.filter((u) => typeof u === "string" && /^https?:\/\//i.test(u)))];
  // Same-host redirects may enter a different cookie path.
  const asked = web.slice(0, JAR_HOSTS_MAX);
  const sites = pages.filter((p) => typeof p === "string" && /^https?:\/\//i.test(p));
  const seen = new Set();
  const cookieJar = [];
  for (const url of asked) {
    const listed = [...(await cookiesFor(url, ctx)), ...(await partitionedFor(url, ctx, [...sites, url]))];
    for (const c of listed) {
      const key = `${c.name}\u0000${c.domain}\u0000${c.path}`;
      if (seen.has(key) || cookieJar.length >= JAR_MAX) continue;
      seen.add(key);
      cookieJar.push(jarCookie(c));
    }
  }
  const cookies = web.length ? await cookieHeader(web[0], ctx) : "";
  return cookieJar.length ? { cookies, cookieJar } : { cookies };
}

async function cookieHeader(url, ctx) {
  return header(await cookiesFor(url, ctx));
}

async function handOff(d) {
  const message = {
    chromeDownload: true,
    url: d.url,
    finalUrl: d.finalUrl && d.finalUrl !== d.url ? d.finalUrl : "",
    referrer: d.referrer || "",
    // Its address's cookies, and every host's its download went through (#1540).
    ...(await fileCookies([d.url, ...(d.hops || []), d.finalUrl], d, [d.page, d.referrer])),
    filename: d.filename || "",
    // The browser's name is only its address's guess (#948, `addressNamed`): the host checks
    // Options' file types by it, and MDM names the file from the server's own answer.
    ...(d.nameGuessed ? { nameGuessed: true } : {}),
    ...(d.size > 0 ? { size: d.size } : {}),
    ...(d.mime ? { mime: d.mime } : {}),
  };
  return native(message);
}

async function offer(item, url, name) {
  const chain = recent(redirected,url);
  const first = item.url || chain?.from || url;
  const method = recent(methods,first)?.method;
  if (method && method !== "GET") return false;
  const reply = await handOff({
    url:first, finalUrl:url, hops:chain?.from === first ? chain.hops : [],
    referrer:item.referrer, filename:name,
    size:item.totalBytes > 0 ? item.totalBytes : item.fileSize,
    mime:item.mime, storeId:item.cookieStoreId,
  });
  return reply?.ok === true;
}

ext.downloads.onDeterminingFilename.addListener((item,suggest) => {
  const url = item.finalUrl || item.url;
  if (item.incognito || item.paused || item.state !== "in_progress" ||
      (item.danger && item.danger !== "safe") || !/^https?:/i.test(url) ||
      !/^https?:/i.test(item.url || url)) {
    suggest();
    return;
  }
  const name = (item.filename || "").split(/[\\/]/).pop() || "";
  // Do not remove an already completed file. Cancel only after native ACK.
  offer(item,url,name).then(async accepted => {
    if (accepted) await ext.downloads.cancel(item.id);
  }).catch(()=>{}).finally(()=>suggest());
  return true;
});

ext.action.onClicked.addListener(() => native({open:true}));
