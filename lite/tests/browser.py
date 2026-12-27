"""Chromium HTTP session and actual C# receiver. Chrome extension APIs and UI are simulated."""
import http.server
import json
import os
import struct
from pathlib import Path
import subprocess
import sys
import tempfile
import threading
import time
import base64
from playwright.sync_api import sync_playwright

EXT = Path(__file__).resolve().parents[1] / 'chrome'
DATA = bytes(range(256)) * 12289 + b'tail'
requests = []

class Site(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        if self.path == '/':
            self.send_response(200)
            self.send_header('Content-Type', 'text/html')
            self.send_header('Set-Cookie', 'demo=local; HttpOnly; SameSite=Lax; Path=/')
            self.end_headers()
            self.wfile.write(b'Local download test')
            return
        if self.path == '/favicon.ico':
            self.send_error(404)
            return
        self.file()

    def do_POST(self):
        self.file()

    def file(self):
        span = self.headers.get('Range')
        requests.append((self.path, self.command, bool(span)))
        if (self.headers.get('Cookie') != 'demo=local' or
                (span and (self.path.startswith('/denied?') or self.headers.get('If-Range') != '"file-1"'))):
            self.send_error(403)
            return
        start, end = map(int, span[6:].split('-')) if span else (0, len(DATA)-1)
        self.send_response(206 if span else 200)
        self.send_header('Content-Type', 'application/octet-stream')
        self.send_header('Content-Disposition', 'attachment; filename="%s.bin"' % self.path[1:])
        self.send_header('Content-Length', str(end-start+1))
        self.send_header('Accept-Ranges', 'bytes')
        self.send_header('ETag', '"file-1"')
        if span:
            self.send_header('Content-Range', f'bytes {start}-{end}/{len(DATA)}')
        self.end_headers()
        try:
            for pos in range(start, end+1, 65536):
                self.wfile.write(DATA[pos:min(pos+65536,end+1)])
                if not span:
                    time.sleep(.02)
        except ConnectionError:
            pass

with tempfile.TemporaryDirectory() as tmp, http.server.ThreadingHTTPServer(('127.0.0.1',0),Site) as site:
    root = Path(tmp)
    threading.Thread(target=site.serve_forever, daemon=True).start()
    def native(message):
        data = json.dumps(message, separators=(',', ':')).encode()
        assert b'demo=local' not in data and b'private-param' not in data
        proc.stdin.write(struct.pack('<I', len(data)) + data)
        proc.stdin.flush()
        if isinstance(message, dict) and message['op'] in ('progress', 'split'):
            return None
        size, = struct.unpack('<I', proc.stdout.read(4))
        return json.loads(proc.stdout.read(size))

    def stage(filename, payload):
        assert Path(filename).parent.name.startswith('MDM-')
        file = root / filename
        assert file.resolve().is_relative_to(root)
        file.parent.mkdir()
        file.write_bytes(base64.b64decode(payload))
        return str(file)

    with sync_playwright() as pw:
        browser = pw.chromium.launch(headless=True, executable_path='/usr/bin/chromium')
        page = browser.new_page()
        page.goto(f'http://127.0.0.1:{site.server_port}/')
        page.expose_function('native', native)
        page.expose_function('stageFile', stage)
        page.evaluate("""() => {
          window.chrome.runtime = {
            id:'test',
            connectNative() {
              let receive, chain = Promise.resolve();
              return {
                onDisconnect:{addListener(){}},
                onMessage:{addListener(f){receive=f}},
                disconnect(){},
                postMessage(m) {
                  chain = chain.then(async () => {
                    const reply = await native(m);
                    if (reply) receive(reply);
                  }).catch(e => {window.problem=String(e)});
                }
              };
            }
          };
          chrome.webRequest = {onHeadersReceived:{addListener(f){window.meta=f}}};
          chrome.downloads = {
            onChanged:{addListener(){},removeListener(){}},
            onDeterminingFilename:{addListener(f){window.offerFile=f}},
            pause:async()=>{}, cancel:async()=>{},
            resume:async()=>{}, search:async()=>[await window.saved]
          };
        }""")
        page.add_script_tag(path=str(EXT/'worker.js'))
        for mode in ['session', 'denied', 'post', 'blob']:
            requests.clear()
            with subprocess.Popen(['mono',sys.argv[1]], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  env=dict(os.environ,HOME=tmp)) as proc:
                try:
                    page.evaluate("""async mode => {
                      const method = mode === 'post' ? 'POST' : 'GET';
                      const url = mode === 'blob' ? URL.createObjectURL(new Blob(['local data']))
                        : location.origin + '/' + mode + '?private-param';
                      const original = await fetch(url, {method});
                      if (!original.ok) throw Error('auth failed');
                      const responseHeaders = [...original.headers].map(([name,value])=>({name,value}));
                      meta({url,method,statusCode:original.status,responseHeaders});
                      window.finished=false;
                      offerFile({url,filename:mode+'.bin',state:'in_progress',id:1}, suggestion=>{
                        if (!suggestion) { window.finished=true; return; }
                        window.saved = original.arrayBuffer().then(async bytes=>{
                          const path = await stageFile(suggestion.filename,encode(new Uint8Array(bytes)));
                          return {state:'complete',filename:path,fileSize:bytes.byteLength};
                        });
                      });
                    }""",mode)
                    if mode == 'session':
                        page.wait_for_function('window.problem || window.finished || false',timeout=10000)
                    for _ in range(100):
                        page.wait_for_timeout(50)
                        assert not page.evaluate("window.problem")
                        if proc.poll() is not None:
                            break
                    assert proc.poll() == 0, mode
                    target = root / (mode+'.bin')
                    assert target.read_bytes() == (b'local data' if mode == 'blob' else DATA)
                    if mode == 'session':
                        assert requests.count(('/session?private-param','GET',True)) == 8, requests
                    if mode == 'post':
                        assert requests == [('/post?private-param','POST',False)], requests
                    if mode == 'denied':
                        assert len(requests) == 2 and requests[1][2], requests
                    print(mode, 'browser transport OK', len(requests), flush=True)
                finally:
                    if proc.poll() is None:
                        proc.kill()
        browser.close()
    site.shutdown()
