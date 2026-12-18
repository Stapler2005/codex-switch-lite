"""Run local-only Responses tests against a freshly built test executable."""
import http.server
import contextlib
import json
import os
import pathlib
import subprocess
import threading
import sys
import tomllib

events = []
efforts = []
probes = []


class Mock(http.server.BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send(self, data, code=200, mime='application/json'):
        body = data.encode() if isinstance(data, str) else json.dumps(data).encode()
        self.send_response(code)
        self.send_header('Content-Type', mime)
        self.send_header('Content-Length', str(len(body)))
        if code == 302:
            self.send_header('Location', '/unexpected')
        self.end_headers()
        self.wfile.write(body)

    def verified(self):
        expected = 'B' if self.path.startswith('/second/') else 'A'
        good = self.headers.get('Authorization') == 'Bearer mock-only-test-' + expected
        events.append((self.command, self.path.split('?')[0], good))
        return good

    def do_GET(self):
        if not self.verified():
            return self.send({}, 401)
        if self.path.startswith('/forbidden/'):
            return self.send('Forbidden', 403, 'text/html')
        if self.path.startswith('/smart/'):
            return self.send({'data': [{'id': 'gpt-image-1'}, {'id': 'text-embedding-3'},
                                       {'id': 'fixture-codex', 'supported_reasoning_levels': [{'effort': 'low'}, {'effort': 'high'}], 'default_reasoning_level': 'high'},
                                       {'id': 'plain-chat'}]})
        if self.path.startswith('/media/'):
            return self.send({'data': [{'id': 'whisper-1'}, {'id': 'gpt-image-1'}]})
        if self.path.startswith('/slow/'):
            threading.Event().wait(2)
            return
        if self.path.startswith('/second/'):
            return self.send({'models': [{'slug': 'fixture-b'}]})
        self.send({'data': [{'id': s} for s in ['fixture-a', 'fixture-b', 'fixture-a']]})

    def do_POST(self):
        data = self.rfile.read(int(self.headers.get('Content-Length', 0)))
        if self.path.startswith('/probe-'):
            packet = json.loads(data)
            value = 'image' if isinstance(packet.get('input'), list) else packet.get('reasoning', {}).get('effort')
            probes.append((self.path.split('/')[1], value))
            assert packet.get('reasoning', {}).get('effort') != 'ultra', 'unexpected ultra wire value'
            if self.path.startswith('/probe-denied/'):
                return self.send({}, 401)
            if self.path.startswith('/probe-limit/') and value == 'high':
                return self.send({}, 429)
            if self.path.startswith('/probe-slow/'):
                threading.Event().wait(1)
                return
        if not self.verified() or self.path.startswith('/denied'):
            return self.send({}, 401)
        if self.path.startswith('/redirect'):
            return self.send({}, 302)
        if self.path.startswith('/empty'):
            return self.send({'status': 'failed'})
        if self.path.startswith('/bad'):
            return self.send('<html>error</html>', 200, 'text/html')
        message = {'type': 'message', 'id': 'msg_fixture', 'role': 'assistant', 'status': 'completed',
                   'content': [{'type': 'output_text', 'text': 'OK', 'annotations': []}]}
        result = {'id': 'resp_fixture', 'status': 'completed', 'output': [message]}
        if 'text/event-stream' in self.headers.get('Accept', '') or self.headers.get('Content-Encoding'):
            if not self.headers.get('Content-Encoding'):
                efforts.append(json.loads(data).get('reasoning', {}).get('effort'))
            packets = [{'type': 'response.created', 'response': {'id': 'resp_fixture'}},
                       {'type': 'response.output_item.done', 'output_index': 0, 'item': message},
                       {'type': 'response.completed', 'response': result}]
            return self.send(''.join('event: ' + item['type'] + '\ndata: ' + json.dumps(item) + '\n\n' for item in packets), mime='text/event-stream')
        req = json.loads(data)
        expected = 'fixture-b' if self.path.startswith('/second/') else 'fixture-a'
        if self.path.startswith('/probe-') and value == 'image':
            import base64
            import io
            from PIL import Image
            assert req.get('model') == expected and req.get('store') is False and req.get('stream') is False
            assert req['input'][0]['role'] == 'user'
            prompt, picture = req['input'][0]['content']
            assert prompt['type'] == 'input_text' and picture['type'] == 'input_image'
            header, encoded = picture['image_url'].split(',', 1)
            assert header == 'data:image/png;base64'
            with Image.open(io.BytesIO(base64.b64decode(encoded, validate=True))) as png:
                assert png.size == (528, 96)
                colors = {(255, 0, 0): 'R', (0, 255, 0): 'G', (0, 0, 255): 'B', (255, 255, 0): 'Y'}
                answer = ''.join(colors[png.getpixel((40+i*64, 48))] for i in range(8))
            assert answer not in prompt['text']
            if self.path.startswith('/probe-reject/'):
                return self.send({'error': {'code': 'unsupported_image_input'}}, 400)
            if self.path.startswith('/probe-downgrade/'):
                return self.send({'error': {'code': 'invalid_request_error'}}, 422)
            if self.path.startswith('/probe-other/'):
                return self.send({'model': 'other', 'output_text': answer})
            if self.path.startswith('/probe-unknown/'):
                answer = 'OK'
            message['content'][0]['text'] = answer
            result.update(model=expected)
            return self.send(result)
        if req.get('model') != expected or req.get('store') is not False or req.get('input') != 'Reply only with OK.':
            return self.send({}, 400)
        level = req.get('reasoning', {}).get('effort')
        if self.path.startswith(('/probe-echo/', '/probe-limit/')):
            result.update(model=expected, reasoning={'effort': level})
        if self.path.startswith('/probe-other/'):
            result.update(reasoning={'effort': level})
        if self.path.startswith('/probe-partial/'):
            if level == 'low':
                return self.send({}, 422)
            if level == 'medium':
                result.update(model=expected, reasoning={'effort': level}, status='incomplete')
            elif level in ('high', 'xhigh'):
                result.update(model=expected, reasoning={'effort': level})
            else:
                return self.send({}, 400)
        if self.path.startswith('/probe-unknown/'):
            result.update(model=expected)
        if self.path.startswith('/probe-downgrade/'):
            result.update(model=expected, reasoning={'effort': 'max'})
        if self.path.startswith('/probe-reject/'):
            if level == 'max':
                return self.send({}, 400)
            result.update(model='other', reasoning={'effort': level})
        if self.path.startswith('/v1/') and 'reasoning' in req and req['reasoning'].get('effort') != 'max':
            return self.send({}, 400)
        self.send(result)


if __name__ == '__main__':
    root = pathlib.Path(__file__).resolve().parent
    with http.server.ThreadingHTTPServer(('127.0.0.1', 0), Mock) as server, contextlib.ExitStack() as cleanup:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        cleanup.callback(worker.join)
        cleanup.callback(server.shutdown)
        port = str(server.server_port)
        home = root / 'fixtures' / ('localhost-' + port)
        if home.exists():
            raise RuntimeError('Fixture already exists, rerun with another port')
        env = {k: v for k, v in os.environ.items() if k.upper() in {'PATH', 'SYSTEMROOT', 'TEMP', 'TMP', 'USERPROFILE', 'WINDIR', 'APPDATA', 'LOCALAPPDATA', 'PROGRAMFILES', 'PROGRAMDATA', 'COMSPEC', 'PATHEXT'}}
        env.update(CODEX_HOME=str(home), NO_PROXY='127.0.0.1,localhost')
        catalog = [str(pathlib.Path(sys.argv[1]).resolve())] if len(sys.argv) == 2 else []
        subprocess.run([str(root / 'Verify.exe'), '--test-loopback', port, *catalog], cwd=root, env=env, check=True, timeout=30)
        assert all(ok and path != '/unexpected' for _, path, ok in events)
        events.clear()
        levels = ['low', 'medium', 'high', 'xhigh', 'max', 'ultra']
        config = tomllib.loads((home/'config.toml').read_text(encoding='utf-8-sig'))
        station = config['model_providers'][config['model_provider']]
        assert station['base_url'] == 'http://127.0.0.1:' + port + '/v1'
        if not catalog:
            assert config['model'] == 'fixture-a' and 'model_reasoning_effort' not in config
            assert pathlib.Path(station['auth']['command']).name == 'RelayAuth-140.exe'
            print('PASS automatic effort with no inherited override and v1.4 helper', flush=True)
        else:
            selected = pathlib.Path(config['model_catalog_json'])
            assert selected.resolve() != pathlib.Path(catalog[0]).resolve()
            original = json.loads(pathlib.Path(catalog[0]).read_text(encoding='utf-8-sig'))['models']
            updated = json.loads(selected.read_text(encoding='utf-8-sig'))['models']
            assert [m for m in original if m['slug'] != 'gpt-6.3-astra'] == [m for m in updated if m['slug'] != 'gpt-6.3-astra']
            assert 'image' in next(m for m in updated if m['slug'] == 'gpt-6.3-astra')['input_modalities']
            assert config['desktop']['enabled-reasoning-efforts'] == levels + ['persistent']
            assert config['model_reasoning_effort'] == 'medium'
            rpc = [dict(id=1, method='initialize', params={'clientInfo':dict(name='codex_work_desktop', version='0.1.0'), 'capabilities':{'experimentalApi': True}}),
                   dict(method='initialized'), dict(id=2, method='config/read', params={'includeLayers':False}),
                   dict(id=3, method='model/list', params={'includeHidden':False})]
            with subprocess.Popen(['codex','--no-daemon','app-server','--stdio'],cwd=home, env=env,
                                  stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, text=True, encoding='utf8') as app:
                def ask(i):
                    app.stdin.write(json.dumps(rpc[i])+'\n')
                    app.stdin.flush()
                    if 'id' not in rpc[i]: return
                    for line in app.stdout:
                        response=json.loads(line)
                        if response.get('id') == rpc[i]['id']: return response['result']
                    raise RuntimeError('missing app-server response')
                ask(0)
                ask(1)
                prefs = ask(2)['config']['desktop']['enabled-reasoning-efforts']
                model = next(m for m in ask(3)['data'] if m['model'] == 'gpt-6.3-astra')
                assert [e['reasoningEffort'] for e in model['supportedReasoningEfforts'] if e['reasoningEffort'] in prefs] == levels
                print('PASS desktop config + six levels via local app-server', flush=True)
                app.stdin.close()
                app.wait(timeout=10)
        for value in levels if catalog else [None]:
            efforts.clear()
            args=['codex','--no-daemon','exec','--ephemeral','--skip-git-repo-check','--strict-config','--sandbox','read-only']
            if value: args.extend(['-c',f'model_reasoning_effort="{value}"'])
            result = subprocess.run(args+['Reply OK. Do not use any tools.'],env=env,cwd=home,capture_output=True,stdin=subprocess.DEVNULL,timeout=35)
            if result.returncode: print(result.stderr.decode('utf8','replace')[-1000:])
            assert ('POST','/v1/responses',True) in events and result.returncode == 0 and b'OK' in result.stdout
            if value:
                assert efforts == [('max' if value=='ultra' else value)]
                print('PASS local CLI selection',value,'request',efforts[-1],flush=True)
            events.clear()
        print('PASS live CLI with the packaged auth helper and mock response')
