"""Newline-delimited JSON controller for a single native preview session."""
import json
import os
import subprocess
import sys
import tempfile
import time
from collections import Counter
from pathlib import Path

from pixel_quality import measure_focus


class RendererProtocol:
    """Dispatch commands through an injected renderer and event-loop scheduler."""

    def __init__(self, renderer, schedule, quit_loop, input_stream, output_stream, *, wayland=False):
        self.renderer = renderer
        self.schedule = schedule
        self.quit_loop = quit_loop
        self.input_stream = input_stream
        self.output_stream = output_stream
        self.wayland = wayland
        self.closed = False
        self.accessibility_jobs = {}
        self.handlers = {
            'catalog': lambda request: self.respond(renderer.catalog(request)),
            'icons': lambda request: self.respond(renderer.icons(request)),
            'themes': lambda request: self.respond(renderer.themes(request)),
            'render': self.render,
            'input': self.input,
            'capture': lambda request: self.respond(renderer.capture()),
            'inspect-accessibility': self.inspect_accessibility,
            'probe-focus': self.probe_focus,
            'inspect-css': lambda request: self.respond(renderer.inspect_css(request)),
        }

    def respond(self, result=None, error=None):
        """Write exactly one protocol envelope, keeping stdout free of diagnostics."""
        print(json.dumps({'error': str(error)} if error is not None else {'result': result},
                         ensure_ascii=True), file=self.output_stream, flush=True)

    def on_input(self, _source, _condition):
        """Read one request; terminate the event loop on end-of-stream."""
        if self.closed:
            return False
        line = self.input_stream.readline()
        if not line:
            self.close()
            self.quit_loop()
            return False
        try:
            request = json.loads(line)
            if not isinstance(request, dict):
                raise ValueError('Request must be a JSON object.')
            method = request.get('method')
            handler = self.handlers.get(method) if isinstance(method, str) else None
            if handler is None:
                raise ValueError('Unknown request method.')
            handler(request)
        except Exception as error:
            self.respond(error=error)
        return True

    def close(self):
        """Reap helper processes and close temporary spools before disposing GTK."""
        if self.closed:
            return
        self.closed = True
        for worker, output in list(self.accessibility_jobs.items()):
            try:
                if worker.poll() is None:
                    worker.kill()
                worker.wait(timeout=3)
            except (OSError, subprocess.TimeoutExpired) as error:
                print(f'AT-SPI cleanup: {error}', file=sys.stderr)
            finally:
                output.close()
        self.accessibility_jobs.clear()

    def finish_capture(self):
        """Capture after the native event loop has processed layout changes."""
        if self.closed:
            return False
        try:
            self.respond(self.renderer.capture())
        except Exception as error:
            self.respond(error=error)
        return False

    def render(self, request):
        """Render and defer capture until the native surface is ready."""
        self.renderer.render(request)
        if self.wayland:
            deadline = time.monotonic() + 5

            def wait_fullscreen():
                if self.closed:
                    return False
                if self.renderer.window.is_fullscreen() or time.monotonic() >= deadline:
                    return self.finish_capture()
                return True

            self.schedule(700, wait_fullscreen)
        else:
            self.schedule(180, self.finish_capture)

    def input(self, request):
        """Forward input and capture the resulting native state."""
        self.renderer.input(request)
        self.schedule(100, self.finish_capture)

    def inspect_accessibility(self, _request):
        """Query AT-SPI in a separate process without blocking GTK dispatch."""
        if not self.renderer.window:
            raise ValueError('Render a widget first.')
        output = tempfile.TemporaryFile()
        try:
            worker = subprocess.Popen([sys.executable, str(Path(__file__).with_name('atspi_inspector.py')), str(os.getpid())],
                                      stdout=output, stderr=subprocess.DEVNULL)
        except Exception:
            output.close()
            raise
        self.accessibility_jobs[worker] = output
        deadline = time.monotonic() + 15

        def poll():
            if self.closed or worker not in self.accessibility_jobs:
                return False
            if worker.poll() is None and time.monotonic() < deadline:
                return True
            try:
                if worker.poll() is None:
                    worker.kill()
                    worker.wait()
                    raise TimeoutError('AT-SPI reader timed out.')
                output.seek(0)
                if worker.returncode:
                    raise RuntimeError('AT-SPI reader exited unsuccessfully.')
                result = json.loads(output.read(4 * 1024 * 1024))
                ids = {identifier: key for key, identifier in self.renderer.objects.items()}
                nodes = result.get('nodes', [])
                counts = Counter(node.get('accessibleId') for node in nodes)
                for node in nodes:
                    identifier = node.get('accessibleId')
                    node['widgetKey'] = ids.get(identifier) if identifier and counts[identifier] == 1 else None
                self.respond(result)
            except Exception as error:
                self.respond(error=error)
            finally:
                output.close()
                self.accessibility_jobs.pop(worker, None)
            return False

        self.schedule(50, poll)

    def probe_focus(self, request):
        """Compare native frames before and after keyboard focus traversal."""
        before = self.renderer.capture()
        self.renderer.input({'kind': 'focus-step', 'backwards': False})

        def finish():
            if self.closed:
                return False
            try:
                after = self.renderer.capture()
                result = {'frame': after, 'measurement': measure_focus(before, after)}
                if request.get('includeBefore') is True:
                    result['beforePng'] = before['png']
                self.respond(result)
            except Exception as error:
                self.respond(error=error)
            return False

        self.schedule(350, finish)
