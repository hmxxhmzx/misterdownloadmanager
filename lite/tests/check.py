import http.server, pathlib, subprocess, sys, tempfile, threading

data = bytes(range(256)) * 8193 + b"end"
requests = []

class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        span = self.headers.get("Range")
        requests.append(span)
        part = span and self.path != "/single"
        start, end = map(int, span[6:].split("-")) if part else (0, len(data)-1)
        self.send_response(206 if part else 200)
        if part:
            self.send_header("Content-Range", f"bytes {start}-{end}/{len(data)}")
        if self.path != "/weak":
            tag = '"changed"' if self.path == "/changed" and self.headers.get("If-Range") else '"stable"'
            self.send_header("ETag", tag)
        self.send_header("Content-Length", str(end-start+1))
        self.end_headers()
        try:
            self.wfile.write(data[start:end+1])
        except ConnectionError:
            pass

with http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server, tempfile.TemporaryDirectory() as folder:
    threading.Thread(target=server.serve_forever, daemon=True).start()
    for mode, count in [('range', 9), ('single', 1), ('weak', 2), ('changed', 10)]:
        requests.clear()
        path = pathlib.Path(folder, mode)
        subprocess.run([*sys.argv[1:], f"http://127.0.0.1:{server.server_port}/{mode}", path],
                       check=True, timeout=30)
        assert path.read_bytes() == data and len(requests) == count, requests
        assert not list(path.parent.glob("*.part"))
        print(mode, 'OK', len(requests))
    server.shutdown()
