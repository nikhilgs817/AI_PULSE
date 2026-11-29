"""Loopback-only Ollama protocol fixture for repeatable many-model UI checks.
No models are downloaded or executed. Fixture names identify synthetic data.
"""
import argparse
import json
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs

parser = argparse.ArgumentParser()
parser.add_argument('--port', type=int, default=11436)
args = parser.parse_args()
models = [dict(name=f'fixture-model-{i:02d}:test', size=1073741824 * i / 2,
               size_vram=1073741824 * i / 4, context_length=8192,
               digest=f'fixture-{i}', details={'quantization_level': 'Q4_K_M'})
          for i in range(1, 13)]

class Handler(BaseHTTPRequestHandler):
    protocol_version = 'HTTP/1.1'  # keep-alive, as Ollama does; HTTP/1.0 closes break pooled clients
    def do_GET(self):
        if self.path not in ('/api/ps', '/api/tags'):
            self.send_error(404)
            return
        body = json.dumps({'models': models}).encode()
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        if self.path in ('/api/v1/query', '/api/v1/query_range'):
            self.prometheus_response()
            return
        # Deterministic /api/generate for the bench checks: right answers except the date case.
        if self.path != '/api/generate':
            self.send_error(404)
            return
        request = json.loads(self.rfile.read(int(self.headers.get('Content-Length', 0))) or b'{}')
        prompt = request.get('prompt', '')
        answers = {'17 * 23': '391', 'Australia': 'Canberra', 'JSON': '{"ok": true}', 'primary colour': 'Red.', 'ISO 8601': '05/03/2026'}
        text = next((a for k, a in answers.items() if k in prompt), 'Air scatters short blue wavelengths more than red ones.')
        time.sleep(0.02)
        body = json.dumps({'model': request.get('model'), 'response': text, 'done': True,
                           'prompt_eval_count': len(prompt.split()), 'eval_count': len(text.split())}).encode()
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def prometheus_response(self):
        args = parse_qs(self.rfile.read(int(self.headers['Content-Length'])).decode())
        query = args.get('query', [''])[0]
        now = int(time.time())
        if self.path.endswith('/query_range'):
            end = int(args['end'][0])
            step = int(args['step'][0])
            result_type = 'matrix'
            result = [dict(metric={}, values=[[end - 2 * step, '1.2'], [end - step, '1.8'], [end, '2.0']])]
        else:
            result_type = 'vector'
            if 'kube_node_status_condition' in query:
                labels = dict(node='fixture-node', aipulse_metric='ready')
                value = '1'
            elif 'kube_pod_status_ready' in query:
                labels = dict(namespace='inference', pod='fixture-pod', container='vllm', aipulse_metric='restarts')
                value = '2'
            else:
                labels = dict(Hostname='fixture-node', UUID='GPU-fixture', aipulse_metric='nvidia_temp')
                value = '65'
            result = [dict(metric=labels, value=[now, value])]
        body = json.dumps(dict(status='success', data=dict(resultType=result_type, result=result))).encode()
        self.send_response(200)
        self.send_header('Content-Type', 'application/json')
        self.send_header('Content-Length', str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def log_message(self, *_):
        pass

print(f'12 synthetic Ollama models on loopback port {args.port}', flush=True)
ThreadingHTTPServer(('127.0.0.1', args.port), Handler).serve_forever()
