"""Run a preview on a private session bus without mixing service logs into JSON stdout."""
import os
import select
import signal
import subprocess
import sys
import threading


def run(command):
    if not command:
        raise ValueError('A preview command is required.')
    env = os.environ.copy()
    for name in ('DBUS_SESSION_BUS_ADDRESS', 'DBUS_SESSION_BUS_PID', 'AT_SPI_BUS_ADDRESS', 'NO_AT_BRIDGE'):
        env.pop(name, None)
    env['GTK_A11Y'] = 'atspi'
    bus = subprocess.Popen(['dbus-daemon', '--session', '--nofork', '--print-address=1'],
                           env=env, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, text=True)
    child = None
    previous = {}

    def interrupt(signum, _frame):
        if child is not None and child.poll() is None:
            child.terminate()
        raise SystemExit(128 + signum)

    try:
        for signum in (signal.SIGINT, signal.SIGTERM):
            previous[signum] = signal.signal(signum, interrupt)
        if not select.select([bus.stdout], [], [], 5)[0]:
            raise TimeoutError('Private D-Bus session startup timed out.')
        address = bus.stdout.readline().strip()
        if not address.startswith('unix:'):
            raise RuntimeError('Private D-Bus session did not return a Unix address.')
        env['DBUS_SESSION_BUS_ADDRESS'] = address

        def drain():
            # Activated services (notably the AT-SPI registry) may print on the
            # bus daemon's stdout. Only the renderer owns protocol stdout.
            for line in bus.stdout:
                print(line, end='', file=sys.stderr, flush=True)

        threading.Thread(target=drain, daemon=True).start()
        child = subprocess.Popen(command, env=env)
        return child.wait()
    finally:
        if child is not None and child.poll() is None:
            child.terminate()
            try:
                child.wait(timeout=3)
            except subprocess.TimeoutExpired:
                child.kill()
                child.wait()
        if bus.poll() is None:
            bus.terminate()
            try:
                bus.wait(timeout=3)
            except subprocess.TimeoutExpired:
                bus.kill()
                bus.wait()
        for signum, handler in previous.items():
            signal.signal(signum, handler)


if __name__ == '__main__':
    try:
        sys.exit(run(sys.argv[1:]))
    except (OSError, ValueError, RuntimeError, TimeoutError) as error:
        print(error, file=sys.stderr)
        sys.exit(1)
