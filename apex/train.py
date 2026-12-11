"""Trains the Apex driver on one map, in every game window given.

    python train.py --map "Long Swirly" --run swirly-v1
    python train.py --map "Long Swirly,Long Test,B03-Race" --run three-maps --load   (one driver, the windows share the maps out)
    python train.py --map A01-Race --run a01 --init runs/swirly-v1/best.pt     (start from a trained driver)
    python train.py --map "Long Swirly" --run swirly-v1 --resume                (carry on a stopped run)
    python train.py --map "Long Swirly" --run swirly-v2 --show 8500 --open      (with a show window, and the page opened)

start.py is the all-in-one: it finds or opens the windows, names the run and calls this.

While it runs, a dashboard page is at http://localhost:8601/ (--dashboard-port, --no-dashboard).
With --show, one more window plays the run's best drive back at normal speed with the picture on
(see show.py). Ctrl-C stops it and saves a checkpoint. The game windows stay as they are."""
import argparse
import json
import multiprocessing as mp
import os
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from config import Config   # noqa: E402


def parse_ports(text):
    ports = []
    for part in text.split(','):
        if '-' in part:
            a, b = part.split('-')
            ports.extend(range(int(a), int(b) + 1))
        else:
            ports.append(int(part))
    return tuple(ports)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--map', required=True)
    ap.add_argument('--run', required=True)
    ap.add_argument('--ports', default='8500-8509')
    ap.add_argument('--speed', type=float, default=None)
    ap.add_argument('--init', default=None, help='start from this saved network')
    ap.add_argument('--resume', action='store_true', help="carry on from the run's checkpoint")
    ap.add_argument('--load', action='store_true', help='have every window load the map first')
    ap.add_argument('--explore', default=None, help='chance of a random action for each window, as 0,0.01,0.05')
    ap.add_argument('--greedy-every', type=int, default=0, help="every n-th run of an exploring car is driven at its best")
    ap.add_argument('--rover', default=None, help='ports of more windows, which drive maps of their own (and move between them)')
    ap.add_argument('--rover-maps', default='', help="the roving window's maps, with commas between them")
    ap.add_argument('--rover-speed', type=float, default=30.0)
    ap.add_argument('--rover-explore', type=float, default=0.03, help='its chance of a random action, on every other run')
    ap.add_argument('--set', nargs='*', default=[], help='settings to change, as name=value')
    ap.add_argument('--dashboard-port', type=int, default=8601, help='the port of the dashboard page')
    ap.add_argument('--no-dashboard', action='store_true', help='train without the dashboard page')
    ap.add_argument('--open', action='store_true', help='open the dashboard page in the browser')
    ap.add_argument('--show', type=int, default=None, help="the port of one more window, which plays the run's best drive back at normal speed with the picture on")
    ap.add_argument('--show-map', default=None, help='the map the show window is on (the first map unless you say)')
    args = ap.parse_args()

    # the show window does not train: it is taken out of the windows that do
    cfg = Config(ports=tuple(p for p in parse_ports(args.ports) if p != args.show))
    if not cfg.ports:
        sys.exit('no window is left to train in')
    if args.speed:
        cfg.speed = args.speed
    if args.explore:
        cfg.epsilons = tuple(float(v) for v in args.explore.split(',') if v)
    for item in args.set:
        name, value = item.split('=', 1)
        old = getattr(cfg, name)
        setattr(cfg, name, type(old)(json.loads(value)) if not isinstance(old, str) else value)

    names = [m.strip() for m in args.map.split(',') if m.strip()]
    rover_names = [m.strip() for m in args.rover_maps.split(',') if m.strip()] if args.rover else []
    line_files, infos, lengths = {}, {}, {}
    for name in names + [m for m in rover_names if m not in names]:
        map_dir = os.path.join(HERE, 'maps', name)
        line_files[name] = os.path.join(map_dir, 'line.txt')
        if not os.path.exists(line_files[name]):
            import prepare_map
            if not prepare_map.prepare(name):
                sys.exit('no line for map %s' % name)
        infos[name] = {}
        if os.path.exists(os.path.join(map_dir, 'info.json')):
            with open(os.path.join(map_dir, 'info.json'), encoding='utf-8') as f:
                infos[name] = json.load(f)
        if (args.load or name in rover_names) and not infos[name].get('file'):
            sys.exit('no map file known for %s: put its .Challenge.Gbx under Documents/TrackMania/Tracks/Challenges and run prepare_map.py' % name)

    run_dir = os.path.join(HERE, 'runs', args.run)
    os.makedirs(run_dir, exist_ok=True)
    with open(os.path.join(run_dir, 'config.json'), 'w') as f:
        json.dump(dict(map=names, rover=args.rover, rover_maps=rover_names, init=args.init, started=time.strftime('%Y-%m-%d %H:%M:%S'), **cfg.to_dict()), f, indent=1)

    from actor import run_actor
    from learner import Learner
    from track import Line

    for name in line_files:
        lengths[name] = Line(line_files[name]).length
        print('Apex on %s: line %.0f m | record %s s | current AI %s s' % (
            name, lengths[name], infos[name].get('record_s'), infos[name].get('current_ai_s')), flush=True)
    # each window takes the maps in turn; on each map the first window drives its best, the rest explore
    car_map = [names[i % len(names)] for i in range(len(cfg.ports))]
    rank = [sum(1 for j in range(i) if car_map[j] == car_map[i]) for i in range(len(cfg.ports))]
    car_eps = [cfg.epsilons[r % len(cfg.epsilons)] for r in rank]
    print('%d windows at speed %g' % (len(cfg.ports), cfg.speed), flush=True)
    caps = {m: cfg.replay if m in names else cfg.replay_small for m in lengths}

    def entry(m):
        return dict(name=m, line=line_files[m], file=infos[m].get('file'))

    # what each car process is given: its port, its maps, and how it drives
    cars = [(cfg.ports[i], [entry(car_map[i])], dict(eps=car_eps[i], greedy_every=args.greedy_every, speed=cfg.speed, load=args.load))
            for i in range(len(cfg.ports))]
    for port in (parse_ports(args.rover) if args.rover else ()):
        if port == args.show:
            continue
        cars.append((port, [entry(m) for m in rover_names],
                     dict(eps=args.rover_explore, greedy_every=2, speed=args.rover_speed, load=True, first_in_line=True)))
        print('window %d drives %s' % (port, ', '.join(rover_names)), flush=True)
    show_map = None
    if args.show is not None:
        show_map = args.show_map or names[0]
        if show_map not in line_files:
            sys.exit('the show window\'s map, %s, is not one of this run\'s maps' % show_map)
        print('window %d shows the best drive on %s' % (args.show, show_map), flush=True)
    for old in ('show.json',):                # the show window's row on the page is this start's own
        try:
            os.remove(os.path.join(run_dir, old))
        except OSError:
            pass
    with open(os.path.join(run_dir, 'cars.json'), 'w') as f:        # for the dashboard: which window is which car
        json.dump([dict(car=i, port=p, maps=[m['name'] for m in maps], eps=o['eps'], speed=o['speed'], greedy_every=o['greedy_every'])
                   for i, (p, maps, o) in enumerate(cars)] +
                  ([dict(car='show', show=True, port=args.show, maps=[show_map])] if args.show is not None else []), f, indent=1)
    dash = None
    if not args.no_dashboard:       # the live dashboard (see dashboard.py), in a process of its own
        import dashboard
        dash = dashboard.start(run_dir, args.dashboard_port)
        print('dashboard: open http://localhost:%d/ in your browser' % args.dashboard_port if dash else
              'dashboard: port %d is taken, so training goes on without it (--dashboard-port picks another)' % args.dashboard_port, flush=True)
        if dash and args.open:
            import webbrowser
            threading.Timer(1.5, webbrowser.open, ['http://localhost:%d/' % args.dashboard_port]).start()
    try:   # the learner goes ahead of the game windows for processor time
        import ctypes
        k32 = ctypes.windll.kernel32
        k32.GetCurrentProcess.restype = ctypes.c_void_p
        k32.SetPriorityClass.argtypes = (ctypes.c_void_p, ctypes.c_uint32)
        k32.SetPriorityClass(k32.GetCurrentProcess(), 0x00000080)       # high
    except Exception:
        pass

    out_q = mp.Queue()
    stop = mp.Event()
    w_qs = [mp.Queue(maxsize=2) for _ in cars]
    show_q = mp.Queue(maxsize=2) if args.show is not None else None    # the show window is sent the weights too
    resume = os.path.join(run_dir, 'checkpoint.pt') if args.resume else None
    learner = Learner(cfg, run_dir, w_qs + ([show_q] if show_q is not None else []), lengths, caps, init=args.init, resume=resume)
    print('learning on %s' % learner.dev, flush=True)
    learner.say('training started: %s' % ', '.join('%s in %d windows' % (m, sum(1 for c in cars if c[1][0]['name'] == m)) for m in lengths))

    first = [True] * len(cars)

    def start(i):
        port, maps, opts = cars[i]
        if not first[i] and len(maps) == 1:
            opts = dict(opts, load=False)         # a car started again keeps the map its window has
        first[i] = False
        p = mp.Process(target=run_actor, daemon=True, args=(i, port, cfg, maps, opts, out_q, w_qs[i], stop, run_dir))
        p.start()
        return p

    procs = [start(i) for i in range(len(cars))]

    def start_show():
        from show import run_show
        p = mp.Process(target=run_show, daemon=True, args=(args.show, cfg, entry(show_map), show_q, stop, run_dir, args.load))
        p.start()
        return p

    shows = [start_show()] if args.show is not None else []

    def watch():
        while not stop.is_set():
            time.sleep(20)
            for i, p in enumerate(procs):
                if not p.is_alive() and not stop.is_set():
                    print('car %d stopped; starting it again' % i, flush=True)
                    procs[i] = start(i)
            if shows and not shows[0].is_alive() and not stop.is_set():
                print('the show window stopped; starting it again', flush=True)
                shows[0] = start_show()

    threading.Thread(target=watch, daemon=True).start()
    try:
        learner.loop(out_q, stop)
    except KeyboardInterrupt:
        print('stopping', flush=True)
    finally:
        stop.set()
        learner.checkpoint()
        learner.log()
        print('parking the cars', flush=True)
        until = time.time() + 25
        late = []
        for p, port in zip(procs + shows, [c[0] for c in cars] + [args.show]):
            p.join(max(until - time.time(), 0.1))
            if p.is_alive():
                p.terminate()
                late.append(port)
        if late:          # a car cut off in the middle of a run did not park itself: it is parked from here
            from park import park
            time.sleep(5)             # the plugin needs about that long to let the old connection go
            parkers = [threading.Thread(target=park, args=(port,), kwargs=dict(say=lambda text: None), daemon=True) for port in late]
            for t in parkers:
                t.start()
            for t in parkers:
                t.join(15)
        print('saved %s' % os.path.join(run_dir, learner.saved_as), flush=True)
        if learner.saved_as != 'checkpoint.pt':
            print('  (the loss was running away when it stopped, so it is kept apart: the last steady network is checkpoint.pt)', flush=True)
        if dash is not None:
            dash.terminate()
        sys.stdout.flush()
        os._exit(0)       # the queues to the cars can hold the process open; everything is saved


if __name__ == '__main__':
    mp.freeze_support()
    main()
