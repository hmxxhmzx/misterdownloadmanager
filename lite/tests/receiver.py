"""Negative tests for the binary native messaging relay and file receiver."""
import base64
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

def send(message):
    data = json.dumps(message, separators=(',', ':')).encode()
    host.stdin.write(struct.pack('<I', len(data)) + data)
    host.stdin.flush()

def receive(op):
    size, = struct.unpack('<I', host.stdout.read(4))
    message = json.loads(host.stdout.read(size))
    assert message['op'] == op
    return message

for mode in ['partial', 'overflow', 'unrelated', 'conflict', 'disconnect']:
    with tempfile.TemporaryDirectory() as home, subprocess.Popen(
            ['mono', sys.argv[1]], env=dict(os.environ, HOME=home),
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE) as host:
        root = Path(home)
        dest = root / 'target.bin'
        try:
            send({'op':'offer','name':dest.name})
            folder = root / receive('hello')['stage']
            send({'op':'choose'})
            receive('save')
            if mode in ('partial','overflow','disconnect'):
                send({'op':'split','size':1048576})
                send([0, base64.b64encode(bytes(131072)).decode()])
                receive('ack')
                if mode == 'partial':
                    send({'op':'finish'})
                elif mode == 'overflow':
                    send([0,'AA=='])
                else:
                    host.stdin.close()
            else:
                if mode == 'conflict':
                    folder.mkdir()
                    dest.write_bytes(b'keep')
                else:
                    folder = root
                source = folder / 'browser.bin'
                source.write_bytes(b'data')
                send({'op':'original', 'size':4, 'path':str(source)})
            assert host.wait(timeout=5) != 0
            if mode in ('unrelated','conflict'):
                assert source.read_bytes() == b'data'
            if mode == 'conflict':
                assert dest.read_bytes() == b'keep'
            else:
                assert not dest.exists()
            assert not list(root.glob('*.part'))
            print(mode, 'safely rejected')
        finally:
            if host.poll() is None:
                host.kill()
