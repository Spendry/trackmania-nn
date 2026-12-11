"""The Apex dashboard: a page that shows a training run while it runs.

Training starts it by itself and prints its address, http://localhost:8601/ unless told
otherwise (see train.py: --dashboard-port, --no-dashboard). It can also be started by hand,
to look at a run that is training or one that has ended:

    python dashboard.py --run general-v9

It shows one run and nothing of any other. It only reads: what training writes into the run's
folder (episodes.csv, train.csv, the cars' and the show window's logs, the best drives' traces)
and the maps' lines. It never touches the trainer or the game.
The page is dashboard.html beside this file, read again each time it loads, so a change to it
shows on the next reload. Only Python's standard library is used."""
import argparse
import csv
import glob
import http.server
import json
import math
import os
import re
import socket
import subprocess
import sys
import threading
import time
import urllib.parse

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_PORT = 8601
PAGE = 'dashboard.html'
MARK = 20.0                    # meters between the points of the along-the-road charts
REASONS = ('finish', 'stall', 'offline', 'slow', 'timeout', 'lost')
LOG_KEEP = 3000                # the newest log lines kept for the page
CONNECTED = re.compile(r'\[car (\d+), port (\d+)\] connected, on (.+) \(explores ([\d.]+)% of the time\)')


class Tail:
    """The complete new lines of a file that is being added to."""

    def __init__(self, path):
        self.path, self.pos, self.rest = path, 0, b''

    def lines(self):
        try:
            size = os.path.getsize(self.path)
        except OSError:
            return []
        if size < self.pos:                       # the file was started again
            self.pos, self.rest = 0, b''
        if size == self.pos:
            return []
        try:
            with open(self.path, 'rb') as f:
                f.seek(self.pos)
                data = f.read()
        except OSError:
            return []
        self.pos += len(data)
        parts = (self.rest + data).split(b'\n')
        self.rest = parts.pop()
        return [p.decode('utf-8', 'replace').rstrip('\r') for p in parts]


def num(text, default=0.0):
    try:
        v = float(text)
        return v if math.isfinite(v) else default
    except (TypeError, ValueError):
        return default


def read_json(path, default=None):
    try:
        with open(path, encoding='utf-8') as f:
            return json.load(f)
    except (OSError, ValueError):
        return default


def read_column(path, n):
    """A file of one number a row, if it has n rows."""
    try:
        with open(path) as f:
            v = [float(r) for r in f.read().split()]
    except (OSError, ValueError):
        return None
    return v if len(v) == n else None


def at_marks(s, values, marks, digits=1):
    """values (known at the distances s) read off at each mark."""
    out, i = [], 0
    for m in marks:
        while i + 1 < len(s) - 1 and s[i + 1] < m:
            i += 1
        a, b = s[i], s[i + 1]
        k = 0.0 if b <= a else min(max((m - a) / (b - a), 0.0), 1.0)
        out.append(round(values[i] + (values[i + 1] - values[i]) * k, digits))
    return out


def mtime(path):
    try:
        return os.path.getmtime(path)
    except OSError:
        return 0.0


class Run:
    """Everything the page shows of one run, kept up to date from the run's files."""

    def __init__(self, run_dir):
        self.dir = os.path.abspath(run_dir)
        self.name = os.path.basename(self.dir)
        self.maps_dir = os.path.join(os.path.dirname(os.path.dirname(self.dir)), 'maps')
        self.boot = '%s-%d' % (self.name, int(time.time() * 1000))
        self.lock = threading.Lock()
        self.last_refresh = 0.0
        self.ep_tail = Tail(os.path.join(self.dir, 'episodes.csv'))
        self.tr_tail = Tail(os.path.join(self.dir, 'train.csv'))
        self.ep_head = self.tr_head = None
        self.ep, self.tr, self.log = [], [], []
        self.log_n = 0                             # lines ever added to the log (the page counts with it)
        self.log_tails = {}
        self.maps = []                             # the maps' names, in the order the page numbers them
        self.offsets = [0.0]                       # training time before each start of the trainer
        self.ep_start = self.tr_start = 0          # which start each file is in
        self.ep_last = self.tr_last = 0.0
        self.t_max = 0.0
        self.cars = {}                             # car number -> what is known of it
        self.learn = {}
        self.geo, self.geo_key = None, None
        self.show = None                           # the show window, when the run has one
        self.refresh()

    # -- the run's files ---------------------------------------------------------------
    def map_index(self, name):
        if name not in self.maps:
            self.maps.append(name)
        return self.maps.index(name)

    def clock(self, wall_s, which):
        """Training time in seconds, carried on over every time the trainer was started again
        (each start counts its own seconds from zero)."""
        last = self.ep_last if which == 'ep' else self.tr_last
        start = self.ep_start if which == 'ep' else self.tr_start
        if wall_s < last - 5.0:
            start += 1
            if start >= len(self.offsets):
                self.offsets.append(self.t_max)
        if which == 'ep':
            self.ep_last, self.ep_start = wall_s, start
        else:
            self.tr_last, self.tr_start = wall_s, start
        t = self.offsets[start] + wall_s
        self.t_max = max(self.t_max, t)
        return round(t, 1)

    def car(self, i):
        if i not in self.cars:
            self.cars[i] = dict(car=i, port=None, map=None, eps=None, every=0, runs=0, last=None, last_t=None, note='', clock='')
        return self.cars[i]

    def refresh(self):
        cfg = read_json(os.path.join(self.dir, 'config.json'), {}) or {}
        self.cfg = cfg
        names = cfg.get('map') or []
        for m in ([names] if isinstance(names, str) else list(names)) + list(cfg.get('rover_maps') or []):
            self.map_index(m)
        listed = read_json(os.path.join(self.dir, 'cars.json'))
        if listed:
            self.show = next((c for c in listed if c.get('show')), None)
            for c in listed:
                if c.get('show'):
                    continue
                k = self.car(int(c['car']))
                k.update(port=c.get('port'), eps=c.get('eps'), every=c.get('greedy_every') or 0)
                if k['map'] is None and c.get('maps'):
                    k['map'] = c['maps'][0]
        else:                                      # a run from before cars.json: the windows in the order training took them
            ports = list(cfg.get('ports') or [])
            eps = list(cfg.get('epsilons') or [0.0])
            main = [m for m in ([names] if isinstance(names, str) else list(names))]
            seen = {}
            for i, p in enumerate(ports):
                k = self.car(i)
                if k['port'] is None and main:
                    m = main[i % len(main)]
                    k.update(port=p, map=m, eps=eps[seen.get(m, 0) % len(eps)])
                    seen[m] = seen.get(m, 0) + 1
            rover = [int(p) for p in re.findall(r'\d+', str(cfg.get('rover') or ''))]
            for j, p in enumerate(rover):
                k = self.car(len(ports) + j)
                if k['port'] is None:
                    k.update(port=p, map=(cfg.get('rover_maps') or [None])[0], every=2)

        for line in self.tr_tail.lines():
            row = next(csv.reader([line]), None)
            if not row:
                continue
            if self.tr_head is None or row[0] == 'wall_s':
                self.tr_head = row
                continue
            d = dict(zip(self.tr_head, row))
            t = self.clock(num(d.get('wall_s')), 'tr')
            self.tr.append([t, int(num(d.get('updates'))), int(num(d.get('transitions'))), int(num(d.get('episodes'))),
                            int(num(d.get('replay'))), num(d.get('loss')), num(d.get('q_mean')),
                            num(d.get('transitions_per_s')), num(d.get('updates_per_s')), int(num(d.get('finishes')))])
            try:
                self.learn = json.loads(d.get('by_map') or '{}')
            except ValueError:
                pass

        for line in self.ep_tail.lines():
            row = next(csv.reader([line]), None)
            if not row:
                continue
            if self.ep_head is None or row[0] == 'wall_s':
                self.ep_head = row
                continue
            d = dict(zip(self.ep_head, row))
            name = d.get('map') or (self.maps[0] if self.maps else '?')
            reason = d.get('reason') or ''
            t = self.clock(num(d.get('wall_s')), 'ep')
            i = int(num(d.get('car')))
            fin = num(d.get('finish_time'), None) if reason == 'finish' else None
            e = [t, i, self.map_index(name), num(d.get('eps')), num(d.get('paced')), int(num(d.get('explore_from'))),
                 num(d.get('race_time')), num(d.get('progress')),
                 REASONS.index(reason) if reason in REASONS else len(REASONS),
                 fin, int(num(d.get('wall_hits'))), num(d.get('top_kmh')), num(d.get('decisions_per_s'))]
            self.ep.append(e)
            k = self.car(i)
            k['runs'] += 1
            k['last'], k['last_t'], k['map'] = e, t, name

        fresh = []
        paths = sorted(glob.glob(os.path.join(self.dir, 'car_*.log'))) + [os.path.join(self.dir, f) for f in ('show.log', 'train.log')]
        for path in paths:
            if path not in self.log_tails:
                self.log_tails[path] = Tail(path)
            base = os.path.basename(path)
            who = int(base[4:-4]) if base.startswith('car_') and base[4:-4].isdigit() else None
            for line in self.log_tails[path].lines():
                if not line.strip():
                    continue
                clock, _, text = line.partition(' ')
                if not re.match(r'^\d\d:\d\d:\d\d$', clock):
                    clock, text = '', line
                fresh.append((clock, who, text))
                if who is not None:
                    k = self.car(who)
                    k['note'], k['clock'] = re.sub(r'^\[car \d+, port \d+\] ', '', text), clock
                    m = CONNECTED.search(text)
                    if m:
                        k['port'] = int(m.group(2))
                        k['map'] = m.group(3)
                        if k['eps'] is None:
                            k['eps'] = round(float(m.group(4)) / 100.0, 4)
        if fresh:
            if len(fresh) > 1:
                fresh.sort(key=lambda r: r[0])      # several files' lines, by the clock they were written at
            self.log.extend(fresh)
            self.log_n += len(fresh)
            del self.log[:-LOG_KEEP]

        self.last_refresh = time.time()

    # -- what the page asks for --------------------------------------------------------
    def state(self, boot, ep, tr, log):
        with self.lock:
            if time.time() - self.last_refresh > 0.7:
                self.refresh()
            if boot != self.boot:
                ep = tr = log = 0
            newest = max(mtime(self.ep_tail.path), mtime(self.tr_tail.path))
            t_new = self.ep[-1][0] if self.ep else 0.0
            cars = []
            for i in sorted(self.cars):
                k = dict(self.cars[i])
                if k['last_t'] is not None and t_new - k['last_t'] < 90:
                    k['state'] = 'driving'
                elif 'not moving' in k['note']:
                    k['state'] = 'stuck'
                elif k['note']:
                    k['state'] = 'waiting'
                else:
                    k['state'] = 'no window'
                cars.append(k)
            maps = []
            for m in self.maps:
                info = read_json(os.path.join(self.maps_dir, m, 'info.json'), {}) or {}
                maps.append(dict(name=m, record_s=info.get('record_s'), record_by=info.get('record_by'),
                                 first_s=info.get('current_ai_s')))
            show = None
            if self.show:                          # the show window: what it last said of itself
                show = dict(port=self.show.get('port'), map=(self.show.get('maps') or [None])[0], state='waiting',
                            text='', clock='', playbacks=0, mode='playback', drive=None, last=None)
                show.update(read_json(os.path.join(self.dir, 'show.json'), {}) or {})
            first_log = self.log_n - len(self.log)
            return dict(boot=self.boot, run=self.name, started=self.cfg.get('started'),
                        age=round(time.time() - newest, 1) if newest else None,
                        speed=self.cfg.get('speed'), step_s=(self.cfg.get('step_ms') or 20) * (self.cfg.get('skip') or 2) / 1000.0,
                        maps=maps, cars=cars, show=show, learn=self.learn,
                        ep=self.ep[ep:ep + 20000], epN=min(len(self.ep), ep + 20000),
                        tr=self.tr[tr:], trN=len(self.tr),
                        log=self.log[max(log - first_log, 0):], logN=self.log_n,
                        geoV=self.geo_version(), traceV=self.trace_version())

    def geo_files(self, m):
        d = os.path.join(self.maps_dir, m)
        return [os.path.join(d, f) for f in ('line.txt', 'height.txt', 'pace.txt', 'rectime.txt')]

    def geo_version(self):
        return int(sum(mtime(p) for m in self.maps for p in self.geo_files(m)))

    def trace_files(self, m):
        return [os.path.join(self.dir, '%s %s.trace.json' % (kind, m)) for kind in ('best', 'last')]

    def trace_version(self):
        return int(sum(mtime(p) * 10 for m in self.maps for p in self.trace_files(m)))

    def geometry(self):
        """Each map's line, and along it every MARK meters: the road's height, and the record run's
        speed and time."""
        with self.lock:
            key = (tuple(self.maps), self.geo_version())
            if key == self.geo_key:
                return self.geo
            out = {}
            for m in self.maps:
                line, height, pace, rectime = self.geo_files(m)
                pts, cps = [], []
                try:
                    with open(line) as f:
                        for row in f:
                            p = row.split()
                            if not p:
                                continue
                            if p[0] == 'cp':
                                cps.append(num(p[1]))
                            elif p[0][0] in '-.0123456789':
                                x, z = float(p[0]), float(p[1])
                                if not pts or math.hypot(x - pts[-1][0], z - pts[-1][1]) > 1e-6:
                                    pts.append((x, z))
                except (OSError, ValueError, IndexError):
                    pts = []
                if len(pts) < 2:
                    continue
                s = [0.0]
                for i in range(1, len(pts)):
                    s.append(s[-1] + math.hypot(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]))
                marks = [i * MARK for i in range(int(s[-1] // MARK) + 1)]
                g = dict(length=round(s[-1], 1), mark=MARK, cps=cps,
                         pts=[[round(pts[i][0], 1), round(pts[i][1], 1), round(s[i], 1)] for i in range(0, len(pts), 2)])
                h = read_column(height, len(pts))
                v = read_column(pace, len(pts))
                rt = read_column(rectime, len(pts))
                if h:
                    g['h'] = at_marks(s, h, marks)
                if v:
                    g['rv'] = at_marks(s, [q * 3.6 for q in v], marks, 0)
                if rt:
                    g['rt'] = at_marks(s, rt, marks, 2)
                out[m] = g
            self.geo, self.geo_key = dict(v=key[1], maps=out), key
            return self.geo

    def traces(self):
        with self.lock:
            out = {}
            for m in self.maps:
                best, last = (read_json(p) for p in self.trace_files(m))
                if best:                           # the page draws the drive, and has no use for its controls
                    best.pop('a', None)
                    best.pop('at', None)
                if best or last:
                    out[m] = dict(best=best, last=last)
            return dict(v=self.trace_version(), maps=out)


def handler(run):
    class Handler(http.server.BaseHTTPRequestHandler):
        def log_message(self, *args):
            pass

        def send(self, body, kind='application/json', code=200):
            data = body if isinstance(body, bytes) else body.encode('utf-8')
            self.send_response(code)
            self.send_header('Content-Type', kind + '; charset=utf-8')
            self.send_header('Content-Length', str(len(data)))
            self.send_header('Cache-Control', 'no-store')
            self.end_headers()
            self.wfile.write(data)

        def do_GET(self):
            url = urllib.parse.urlparse(self.path)
            q = urllib.parse.parse_qs(url.query)

            def arg(name):
                try:
                    return max(int(q.get(name, ['0'])[0]), 0)
                except ValueError:
                    return 0
            try:
                if url.path in ('/', '/' + PAGE):
                    with open(os.path.join(HERE, PAGE), 'rb') as f:
                        self.send(f.read(), 'text/html')
                elif url.path == '/api/state':
                    self.send(json.dumps(run.state(q.get('boot', [''])[0], arg('ep'), arg('tr'), arg('log')), separators=(',', ':')))
                elif url.path == '/api/geo':
                    self.send(json.dumps(run.geometry(), separators=(',', ':')))
                elif url.path == '/api/traces':
                    self.send(json.dumps(run.traces(), separators=(',', ':')))
                else:
                    self.send('not found', 'text/plain', 404)
            except (BrokenPipeError, ConnectionError):
                pass
            except Exception as e:                  # a bad request must not end the page for everyone
                try:
                    self.send(json.dumps(dict(error='%s: %s' % (type(e).__name__, e))), code=500)
                except OSError:
                    pass
    return Handler


def gone(pid):
    """True when the process with this number has ended."""
    if os.name != 'nt':
        try:
            os.kill(pid, 0)
            return False
        except OSError:
            return True
    import ctypes
    k32 = ctypes.windll.kernel32
    k32.OpenProcess.restype = ctypes.c_void_p
    k32.OpenProcess.argtypes = (ctypes.c_uint32, ctypes.c_int, ctypes.c_uint32)
    k32.WaitForSingleObject.argtypes = (ctypes.c_void_p, ctypes.c_uint32)
    k32.CloseHandle.argtypes = (ctypes.c_void_p,)
    h = k32.OpenProcess(0x00100000, 0, pid)        # SYNCHRONIZE
    if not h:
        return True
    ended = k32.WaitForSingleObject(h, 0) == 0
    k32.CloseHandle(h)
    return ended


def port_free(port):
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
        try:
            s.bind(('127.0.0.1', port))
            return True
        except OSError:
            return False


def start(run_dir, port=DEFAULT_PORT):
    """Starts the dashboard for a run in a process of its own, which ends when this one does.
    Returns that process, or None (training goes on without the page) if the port is taken."""
    if not port_free(port):
        return None
    try:
        err = open(os.path.join(run_dir, 'dashboard.log'), 'a')
    except OSError:
        err = subprocess.DEVNULL
    return subprocess.Popen([sys.executable, os.path.join(HERE, 'dashboard.py'), '--run-dir', run_dir,
                             '--port', str(port), '--parent', str(os.getpid())],
                            stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=err)


def serve(run_dir, port, parent=None, say=print):
    run = Run(run_dir)
    http.server.ThreadingHTTPServer.daemon_threads = True
    http.server.ThreadingHTTPServer.allow_reuse_address = False    # two dashboards must not share a port unnoticed
    server = http.server.ThreadingHTTPServer(('127.0.0.1', port), handler(run))
    if parent:
        def watch():
            while not gone(parent):
                time.sleep(2.0)
            os._exit(0)
        threading.Thread(target=watch, daemon=True).start()
    say('Apex dashboard for %s: open http://localhost:%d/ in your browser (Ctrl-C ends it)' % (run.name, port))
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass


def main():
    ap = argparse.ArgumentParser(description='Shows an Apex training run as a page in the browser.')
    ap.add_argument('--run', default=None, help='the name of a run in the runs folder (the newest one if left out)')
    ap.add_argument('--run-dir', default=None, help="or the run's folder itself")
    ap.add_argument('--port', type=int, default=DEFAULT_PORT)
    ap.add_argument('--parent', type=int, default=None, help='end when the process with this number ends')
    ap.add_argument('--open', action='store_true', help='open the page in the default browser as well')
    args = ap.parse_args()
    run_dir = args.run_dir
    if not run_dir:
        runs = os.path.join(HERE, 'runs')
        if args.run:
            run_dir = os.path.join(runs, args.run)
        else:
            found = [d for d in glob.glob(os.path.join(runs, '*')) if os.path.exists(os.path.join(d, 'episodes.csv'))]
            if not found:
                sys.exit('no run found in %s' % runs)
            run_dir = max(found, key=lambda d: mtime(os.path.join(d, 'episodes.csv')))
    if not os.path.isdir(run_dir):
        sys.exit('no such run: %s' % run_dir)
    if not port_free(args.port):
        sys.exit('port %d is taken: a dashboard may already be running (try --port)' % args.port)
    if args.open:
        import webbrowser
        threading.Timer(1.0, webbrowser.open, ['http://localhost:%d/' % args.port]).start()
    serve(run_dir, args.port, args.parent)


if __name__ == '__main__':
    main()
