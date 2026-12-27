// SPDX-License-Identifier: GPL-3.0-or-later
// Only the browser talks to the site. Never export cookies, request headers, POST
// bodies, signed URLs or browsing history to the native host.
const candidates = new Map();
const ranges = 8;
const block = 192 * 1024;
const urlKey = url => url.split('#')[0];

function remember(response) {
  if (response.incognito || response.initiator === 'chrome-extension://' + chrome.runtime.id) return;
  const key = urlKey(response.url);
  candidates.delete(key);
  if (response.method !== 'GET' || response.statusCode !== 200) return;
  const headers = new Map(response.responseHeaders?.map(h => [h.name.toLowerCase(), h.value]));
  const size = Number(headers.get('content-length'));
  if (!Number.isSafeInteger(size) || size < 1048576 || headers.has('content-encoding') ||
      headers.get('accept-ranges') === 'none') return;
  const tag = headers.get('etag');
  const modified = headers.get('last-modified');
  // RFC 9110 8.8.2.2: a Last-Modified date can be strong if sufficiently
  // before Date. Never substitute a date for a weak ETag.
  if (tag ? !/^"[^"]*"$/.test(tag) :
      !(Date.parse(headers.get('date')) - Date.parse(modified) >= 60000)) return;
  if (candidates.size >= 64) candidates.delete(candidates.keys().next().value);
  const entry = {size, validator: tag || modified, field: tag ? 'etag' : 'last-modified'};
  candidates.set(key, entry);
  setTimeout(() => { if (candidates.get(key) === entry) candidates.delete(key); }, 15000);
}

chrome.webRequest.onHeadersReceived.addListener(remember, {
  urls: ['http://*/*', 'https://*/*'], types: ['main_frame','sub_frame','other','xmlhttprequest']
}, ['responseHeaders']);

function encode(bytes) {
  if (bytes.toBase64) return bytes.toBase64();
  let binary = '';
  for (let i = 0; i < bytes.length; i += 8192)
    binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(binary);
}

async function accelerate(url, candidate, port, pending, signal) {
  const {size, validator, field} = candidate;
  const step = Math.floor(size / ranges);
  port.postMessage({op:'split', size});
  async function request(i) {
    const start = i * step;
    const end = i === ranges - 1 ? size - 1 : start + step - 1;
    const response = await fetch(url, {
      credentials: 'include', redirect: 'error', cache: 'no-store', signal,
      headers: {Range: 'bytes=' + start + '-' + end, 'If-Range': validator}
    });
    const h = response.headers;
    if (response.status !== 206 || h.has('content-encoding') || h.get(field) !== validator ||
        h.get('content-range') !== 'bytes ' + start + '-' + end + '/' + size)
      throw Error('Range refused');
    return {reader:response.body.getReader(), length:end-start+1};
  }
  async function part(i, {reader, length}) {
    const buffer = new Uint8Array(block);
    let used = 0, left = length;
    // At most one unacknowledged block per part, even with a slow disk.
    async function flush() {
      if (signal.aborted) throw Error('Stopped');
      await new Promise((resolve, reject) => {
        pending.set(i, {resolve, reject});
        port.postMessage([i, encode(buffer.subarray(0, used))]);
      });
      used = 0;
    }
    while (true) {
      const {value, done} = await reader.read();
      if (done) break;
      left -= value.length;
      if (left < 0) throw Error('Excess bytes');
      for (let pos = 0; pos < value.length;) {
        const take = Math.min(value.length - pos, block - used);
        buffer.set(value.subarray(pos, pos + take), used);
        pos += take;
        used += take;
        if (used === block) await flush();
      }
    }
    if (left) throw Error('Incomplete range');
    if (used) await flush();
  }
  // Use the first real part as the probe. A refused request costs one
  // extra GET, not eight full-file transfers.
  const first = await request(0);
  await Promise.all(Array.from({length:ranges}, async (_, i) =>
    part(i, i === 0 ? first : await request(i))));
}

function offer(item, suggest) {
  const url = item.finalUrl || item.url;
  if (item.incognito || item.paused || item.state !== 'in_progress' ||
      item.byExtensionId || !/^(https?:\/\/|blob:|data:)/i.test(url) ||
      (item.danger && item.danger !== 'safe')) {
    suggest();
    return;
  }
  const key = urlKey(url);
  let candidate = candidates.get(key);
  candidates.delete(key);
  if (item.totalBytes > 0 && candidate?.size !== item.totalBytes) candidate = null;
  const name = item.filename.split(/[\\/]/).pop() || 'download.bin';
  const pending = new Map();
  const controller = new AbortController();
  let port, stage, ended = false, suggested = false, paused = false;
  let timer, poll, reservation;
  function changed(delta) {
    if (delta.id === item.id && delta.state?.current === 'interrupted') release();
  }
  function answer(options) {
    if (suggested) return;
    suggested = true;
    if (options) suggest(options);
    else suggest();
  }
  function stopRanges() {
    controller.abort();
    for (const p of pending.values()) p.reject(Error('Stopped'));
    pending.clear();
  }
  function stop() {
    ended = true;
    clearTimeout(timer);
    clearTimeout(poll);
    clearTimeout(reservation);
    stopRanges();
    chrome.downloads.onChanged.removeListener(changed);
    port?.disconnect();
  }
  async function resume() {
    if (!paused) return;
    paused = false;
    await chrome.downloads.resume(item.id).catch(() => {});
  }
  async function release() {
    if (ended) return;
    stop();
    answer();
    await resume();
  }

  // Preserve the actual browser response for forms, blobs, one-use URLs,
  // restricted referrers and servers which reject or change a range.
  async function follow() {
    if (ended) return;
    try {
      const [d] = await chrome.downloads.search({id:item.id});
      if (ended) return;
      if (!d || d.state === 'interrupted') return release();
      if (d.state === 'complete') {
        port.postMessage({op:'original', path:d.filename, size:d.fileSize});
        return;
      }
      port.postMessage({op:'progress', received:d.bytesReceived, size:d.totalBytes});
      poll = setTimeout(follow, 500);
    } catch { await release(); }
  }
  function reserve() {
    answer({filename:stage + '/' + name, conflictAction:'uniquify'});
  }
  async function original() {
    stopRanges();
    clearTimeout(timer);
    if (ended) return;
    reserve();
    await resume();
    await follow();
  }
  function resetTimeout() {
    clearTimeout(timer);
    timer = setTimeout(stopRanges, 30000);
  }
  async function message(m) {
    if (ended) return;
    if (m.op === 'hello' && !stage && /^MDM-[a-f0-9]{32}$/.test(m.stage)) {
      clearTimeout(timer);
      stage = m.stage;
      // Chrome can already have received a small file while waiting for
      // the filename. Use its original bytes if the transfer cannot pause.
      try {
        await chrome.downloads.pause(item.id);
        paused = true;
      } catch {
        const [current] = await chrome.downloads.search({id:item.id});
        if (!current || current.state !== 'in_progress') return release();
        candidate = null;
      }
      if (ended) return resume();
      // A save dialog can outlast Chrome's filename decision window.
      // Reserve the temporary location while an original transfer is paused.
      if (paused && !candidate) reservation = setTimeout(reserve, 8000);
      port.postMessage({op:'choose'});
    } else if (m.op === 'save' && stage) {
      if (!candidate) return original();
      resetTimeout();
      try {
        await accelerate(url, candidate, port, pending, controller.signal);
        clearTimeout(timer);
        port.postMessage({op:'finish'});
      } catch { await original(); }
    } else if (m.op === 'ack' && pending.has(m.index)) {
      resetTimeout();
      pending.get(m.index).resolve();
      pending.delete(m.index);
    } else if (m.op === 'done' || m.op === 'cancel') {
      stop();
      if (!suggested || m.op === 'cancel') {
        try { await chrome.downloads.cancel(item.id); }
        catch { await resume(); }
      }
      answer();
    } else if (m.op !== 'ack') {
      await release();
    }
  }
  try {
    chrome.downloads.onChanged.addListener(changed);
    port = chrome.runtime.connectNative('org.mdm.lite');
    port.onDisconnect.addListener(() => { void chrome.runtime.lastError; release(); });
    port.onMessage.addListener(m => message(m).catch(release));
    timer = setTimeout(release, 5000);
    port.postMessage({op:'offer', host:new URL(url).hostname, name});
  } catch { release(); }
  return true;
}
chrome.downloads.onDeterminingFilename.addListener(offer);
