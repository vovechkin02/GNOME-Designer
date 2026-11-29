#!/usr/bin/env python3
"""Exercise actual private bus and child process lifetime on EOF and termination."""
import json
import os
import select
import shutil
import signal
import subprocess
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CHILD = '''import json, os, sys
print(json.dumps({'bus': os.environ['DBUS_SESSION_BUS_ADDRESS'], 'pid': os.getpid()}), flush=True)
sys.stdin.read()
'''


@unittest.skipUnless(shutil.which('dbus-daemon') and shutil.which('dbus-send'), 'D-Bus CLI required')
class PrivateSessionLifetimeTests(unittest.TestCase):
    def exercise(self, terminate):
        process = subprocess.Popen([sys.executable, str(ROOT / 'renderers/private_session.py'), sys.executable, '-c', CHILD],
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            self.assertTrue(select.select([process.stdout], [], [], 8)[0], 'Private session did not start')
            state = json.loads(process.stdout.readline())
            command = ['dbus-send', '--bus=' + state['bus'], '--print-reply', '--dest=org.freedesktop.DBus',
                       '/org/freedesktop/DBus', 'org.freedesktop.DBus.GetId']
            self.assertEqual(subprocess.run(command, capture_output=True, timeout=3).returncode, 0)
            if terminate:
                process.send_signal(signal.SIGTERM)
            else:
                process.stdin.close()
            self.assertEqual(process.wait(timeout=12), 143 if terminate else 0)
            self.assertNotEqual(subprocess.run(command, capture_output=True, timeout=3).returncode, 0)
            with self.assertRaises(ProcessLookupError):
                os.kill(state['pid'], 0)
            self.assertEqual(process.stdout.read(), '')
        finally:
            if process.poll() is None:
                process.terminate()
                try:
                    process.wait(timeout=8)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
            for stream in (process.stdin, process.stdout, process.stderr):
                if stream and not stream.closed:
                    stream.close()

    def test_eof_reaps_child_and_bus(self):
        self.exercise(False)

    def test_sigterm_reaps_child_and_bus(self):
        self.exercise(True)


if __name__ == '__main__':
    unittest.main()
