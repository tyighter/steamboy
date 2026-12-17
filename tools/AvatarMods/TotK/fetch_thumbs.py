"""Fetch original catalog art through the 360sona runtime in headless Chromium."""
from http.server import BaseHTTPRequestHandler, HTTPServer
from io import BytesIO
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import tempfile
import time

from PIL import Image


PAGE = """<!doctype html><meta charset="utf-8">
<div id="avatar"></div>
<script src="https://360sona.com/sona-runtime.js"></script>
<script>
(async () => {
  const errors = {};
  let runtime;
  try {
    runtime = new SonaRuntime(document.querySelector('#avatar'));
    const pending = __ITEMS__;
    async function worker() {
      while (pending.length) {
        const id = pending.shift();
        try {
          const blob = await runtime.thumb(id);
          if (!(blob instanceof Blob) || !blob.size) throw Error('Empty catalog thumbnail');
          const response = await fetch(id, {method:'POST', body:blob});
          if (!response.ok) throw Error('Invalid catalog image');
        } catch (error) {
          errors[id] = String(error);
        }
      }
    }
    await Promise.all(Array.from({length:Math.min(pending.length, 4)}, worker));
  } catch (error) {
    errors.runtime = String(error);
  } finally {
    await fetch('done', {method:'POST', body:JSON.stringify(errors)});
    runtime?.destroy();
  }
})();
</script>"""
ITEM_ID = re.compile(r'[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}', re.IGNORECASE)


def store_image(cache, id, data):
    with Image.open(BytesIO(data)) as source:
        if max(source.size) > 2048:
            raise ValueError('Catalog thumbnail is too large.')
        image = source.convert('RGBA')
    if not image.getbbox():
        raise ValueError('Catalog thumbnail is transparent.')
    with tempfile.TemporaryDirectory(dir=cache) as temp:
        path = Path(temp)/'thumbnail.png'
        image.save(path)
        path.replace(cache/f'{id}.png')


def fetch_in_browser(browser, cache, items):
    prefix = '/' + secrets.token_urlsafe(24) + '/'
    page = PAGE.replace('__ITEMS__', json.dumps(sorted(items))).encode('utf-8')
    errors = {}
    finished = False

    class Request(BaseHTTPRequestHandler):
        timeout = 5

        def log_message(self, *_):
            pass

        def do_GET(self):
            if self.path != prefix:
                self.send_error(404)
                return
            self.send_response(200)
            self.send_header('Content-Type', 'text/html; charset=utf-8')
            self.send_header('Content-Length', str(len(page)))
            self.end_headers()
            self.wfile.write(page)

        def do_POST(self):
            nonlocal finished
            key = self.path.removeprefix(prefix)
            if key == self.path or (key != 'done' and key not in items):
                self.send_error(404)
                return
            try:
                length = int(self.headers.get('Content-Length', '0'))
                if not 0 < length <= 2_000_000:
                    raise ValueError('Invalid thumbnail response size.')
                data = self.rfile.read(length)
                if key == 'done':
                    errors.update(json.loads(data))
                    finished = True
                else:
                    store_image(cache, key, data)
            except (OSError, ValueError):
                self.send_error(400)
                return
            self.send_response(204)
            self.end_headers()

    with HTTPServer(('127.0.0.1', 0), Request) as server, \
         tempfile.TemporaryDirectory(prefix='steamboy-thumbs-', ignore_cleanup_errors=True) as profile:
        server.timeout = 0.25
        address = f'http://127.0.0.1:{server.server_port}{prefix}'
        with subprocess.Popen([str(browser), '--headless=new', f'--user-data-dir={profile}',
                               '--no-first-run', '--no-default-browser-check', address],
                              stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                              creationflags=subprocess.CREATE_NO_WINDOW) as process:
            try:
                deadline = time.monotonic() + 50
                while not finished and process.poll() is None and time.monotonic() < deadline:
                    server.handle_request()
            finally:
                if process.poll() is None:
                    process.terminate()
    if not finished:
        errors['runtime'] = f'{browser.name} closed or timed out.'
    return errors


def fetch_catalog(cache, items):
    missing = {item for item in items if ITEM_ID.fullmatch(item) and not (cache/f'{item}.png').is_file()}
    if not missing:
        return
    cache.mkdir(parents=True, exist_ok=True)
    roots = (os.environ.get('ProgramFiles'), os.environ.get('ProgramFiles(x86)'), os.environ.get('LOCALAPPDATA'))
    executables = ('Google/Chrome/Application/chrome.exe', 'Microsoft/Edge/Application/msedge.exe')
    browsers = dict.fromkeys(Path(root)/exe for exe in executables for root in roots
                            if root and (Path(root)/exe).is_file())
    errors = {'runtime': 'Chrome or Edge is required to fetch uncached catalog thumbnails.'}
    for browser in browsers:
        try:
            errors = fetch_in_browser(browser, cache, missing)
        except OSError as error:
            errors = {'runtime': str(error)}
        missing = {item for item in missing if not (cache/f'{item}.png').is_file()}
        if not missing:
            return
    for key, error in errors.items():
        print(f'360sona thumbnail fetch ({key}): {error}', flush=True)
