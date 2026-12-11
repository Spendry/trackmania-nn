"""A stand-in for game windows, to check Apex's own plumbing with no game open: the all-in-one
start, the trainer's start and stop, the dashboard and the show window. It speaks the link
plugin's messages on the ports given and moves a toy car along a map's line. Nothing about it
says how the real game drives, so no result from it is a result.

    python standin_game.py A01-Race 9300 9301 9302 9303
    python start.py --first-port 9300 --windows 4 --rovers 0 --map A01-Race --no-launch --no-open --dashboard-port 9681

--jitter PORT makes that window's car a little different every run, as a game that does not
repeat a drive would be. --slow PORT makes that window drive a little differently below ten
times speed, so a drive made fast is not repeated slow while slow drives repeat each other.
--frozen PORT gives that window a car that ignores the controls for its first 30 seconds, and
then starts its race again, as Delete pressed in a real window does. Use ports well away from the real windows' (8500 to 8510), and a copy
of this folder if the check should leave no run behind in runs."""
import json
import math
import os
import random
import socket
import struct
import sys
import threading
import time

apex = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, apex)

import numpy as np   # noqa: E402

from track import Line   # noqa: E402

STEP = struct.Struct('<i6i15f')
MAPS = {}
for name in os.listdir(os.path.join(apex, 'maps')):
    MAPS[name] = Line(os.path.join(apex, 'maps', name, 'line.txt'))


def window(port, map_name, jitter, slow=False, frozen=False):
    srv = socket.socket()
    srv.bind(('127.0.0.1', port))
    srv.listen(1)
    while True:
        c, _ = srv.accept()
        c.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        f = c.makefile('rb')
        line = MAPS[map_name]
        speed = 1.0
        s = lat = v = 0.0
        t_ms = 0
        fin = 0
        ctl = (0.0, 0, 0)
        rnd = random.Random(port)
        thaw = time.time() + 30.0 if frozen else 0.0
        try:
            while True:
                x, z = line.at(np.array([s, s + 1.0]))
                hx, hz = float(x[1] - x[0]), float(z[1] - z[0])
                n = math.hypot(hx, hz) or 1.0
                hx, hz = hx / n, hz / n
                h = line.height(np.array([s]))
                y = float(h[0]) if h is not None else 10.0
                bits = 15 | (512 if abs(lat) >= 9.0 else 0)
                c.sendall(STEP.pack(1, t_ms, 0, 0, 1 if fin else 0, fin, bits,
                                    float(x[0]) - hz * lat, y, float(z[0]) + hx * lat,
                                    hx * v, 0.0, hz * v,
                                    hz, 0.0, -hx, 0.0, 1.0, 0.0, hx, 0.0, hz))
                while True:                       # commands are taken as they come; anything else answers the step
                    kind = struct.unpack('<i', f.read(4))[0]
                    if kind != 10:
                        break
                    text = f.read(struct.unpack('<i', f.read(4))[0]).decode('ascii')
                    if text.startswith('set speed'):
                        speed = float(text.split()[-1])
                    elif text.startswith('map '):
                        want = text[4:].strip('"')
                        for nm in MAPS:
                            info = json.load(open(os.path.join(apex, 'maps', nm, 'info.json'), encoding='utf-8'))
                            if info.get('file') == want or nm in want:
                                map_name, line = nm, MAPS[nm]
                        for _ in range(3):          # out of the race for a moment, as a load is
                            c.sendall(struct.pack('<ii', 2, 0))
                            time.sleep(0.1)
                        s = lat = v = 0.0
                        t_ms = fin = 0
                if kind == 2:
                    s = lat = v = 0.0
                    t_ms = fin = 0
                    ctl = (0.0, 0, 0)
                elif kind == 1:
                    st, gas, brake = struct.unpack('<3i', f.read(12))
                    ctl = (st / 65536.0, gas, brake)
                else:
                    ctl = (0.0, 0, 0)
                if thaw and time.time() > thaw:      # "Delete": the race starts again, and the car answers from now on
                    thaw = 0.0
                    s = lat = v = 0.0
                    t_ms = fin = 0
                elif thaw:
                    t_ms += 20                    # a frozen car: the clock runs and nothing moves
                elif kind != 2 and not fin:
                    dt = 0.02
                    v += (14.0 if ctl[1] else -3.0) * dt - (30.0 * dt if ctl[2] else 0.0)
                    v = min(max(v, 25.0 if t_ms > 400 else 0.0), 75.0)
                    lat = min(max(lat + ctl[0] * 6.0 * dt * v / 40.0, -9.0), 9.0)
                    if jitter:
                        v *= 1.0 + rnd.uniform(-0.01, 0.01)
                    if slow and speed < 10:
                        v *= 0.9995
                    s += v * dt
                    t_ms += 20
                    if s >= line.length - 0.5:
                        fin = t_ms
                if speed < 10:
                    time.sleep(0.02 / speed)
        except (OSError, struct.error):
            pass
        finally:
            c.close()
            time.sleep(1.0)


args = sys.argv[1:]
if len(args) < 2:
    sys.exit(__doc__)
jitter, slow, frozen = set(), set(), set()
for flag, ports in (('--jitter', jitter), ('--slow', slow), ('--frozen', frozen)):
    while flag in args:
        i = args.index(flag)
        ports.add(int(args[i + 1]))
        del args[i:i + 2]
for p in args[1:]:
    threading.Thread(target=window, args=(int(p), args[0], int(p) in jitter, int(p) in slow, int(p) in frozen), daemon=True).start()
print('stand-in windows on %s: %s' % (args[0], ', '.join(args[1:])), flush=True)
while True:
    time.sleep(60)
