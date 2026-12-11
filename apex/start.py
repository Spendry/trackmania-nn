"""The all-in-one start for Apex: one command that opens what is missing and starts the rest.

    start.bat            (double-click it)
    python start.py      (the same, from a console)

What it does, in order:

1. Looks for the game windows on ports 8500 to 8510. Those that are not open it opens through
   TrackMania ModLoader, each with the link plugin on its own port, the way the project's own
   launcher does. Signing in to the game in a new window is yours to do; it waits for you.
2. Starts training in the open windows as a new run, named for the date and time, carried on
   from the newest saved network. Each start is a run of its own, so the dashboard shows what
   this start has done and nothing older. Every training window drives the one map, Long Swirly
   unless you name another.
3. Opens that run's dashboard page in the browser.
4. Keeps one window back as the show window: it plays the run's best drive at normal speed with
   the picture on (see show.py).
5. Makes each training window small, in the bottom right corner of the screen, once its car is
   driving, so the show window has the screen (see windows.py; `windows.py restore` undoes it).

Ctrl-C in its console stops all of it: the network is saved and every car is put back on its
start line. The game windows stay open.

    python start.py --no-show             every open window trains
    python start.py --show 8504           that window is the show window
    python start.py --from "runs/general-v9/best Long Swirly.pt"      start from this network
    python start.py --fresh               start from an untrained network
    python start.py --map A01-Race        another map
    python start.py --rovers 2            the last two windows drive a second map (Long Test, or --rover-maps)
    python start.py --no-launch           never open a game window
    python start.py --no-load             never have a window load its map
    python start.py --resume              carry on the newest run instead of starting a new one
    python start.py --big                 leave the training windows their size"""
import argparse
import glob
import json
import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)


def listening():
    """The ports of this computer that something is listening on."""
    try:
        out = subprocess.run(['netstat', '-an', '-p', 'TCP'], capture_output=True, text=True, timeout=30).stdout
    except (OSError, subprocess.SubprocessError):
        return set()
    ports = set()
    for row in out.splitlines():
        p = row.split()
        if len(p) >= 3 and p[0] == 'TCP' and p[2] in ('0.0.0.0:0', '[::]:0'):       # a listener has nobody at the far end
            try:
                ports.add(int(p[1].rsplit(':', 1)[1]))
            except ValueError:
                pass
    return ports


def open_windows(ports, profile):
    """Opens a game window for each port through ModLoader, with the plugin told its port.
    True when ModLoader was there to do it."""
    loader = os.environ.get('TMNN_TMLOADER') or os.path.join(os.environ.get('LOCALAPPDATA', ''), 'TMLoader', 'TMLoader.exe')
    if not os.path.exists(loader):
        print('No TrackMania ModLoader at %s. Install it, or set TMNN_TMLOADER to the path of TMLoader.exe.' % loader)
        return False
    plugin = os.path.join(os.path.expanduser('~'), 'Documents', 'TMInterface', 'Plugins', 'TrackmaniaNN.as')
    if not os.path.exists(plugin):
        print('The link plugin is not in %s.' % os.path.dirname(plugin))
        print('The project\'s own launcher puts it there: run "dotnet run -- --game launch 1" in the project folder once.')
        return False
    for port in ports:
        subprocess.Popen('"%s" run TmForever "%s" /configstring="set tmnn_port %d"' % (loader, profile, port))
        print('  opened a window on port %d' % port, flush=True)
        time.sleep(3)
    return True


def newest_run(runs):
    """The name of the run whose checkpoint was saved last, or None."""
    found = glob.glob(os.path.join(runs, '*', 'checkpoint.pt'))
    return os.path.basename(os.path.dirname(max(found, key=os.path.getmtime))) if found else None


def shrink_when_driving(run_dir, ports, give_up_s=3600):
    """Makes each training window small once its car has driven a run: then the window is on its
    map and needs nothing more from anyone. A window still being signed in or loaded keeps its size."""
    import csv
    import threading

    def work():
        try:
            import windows
        except Exception as e:
            print('the training windows stay their size: %s' % e)
            return
        slot = {p: i for i, p in enumerate(sorted(ports))}
        left = set(ports)
        runs_file = os.path.join(run_dir, 'episodes.csv')
        try:
            with open(runs_file, newline='') as f:
                before = sum(1 for _ in f)            # a run carried on: only this start's drives count
        except OSError:
            before = 0
        started = time.time()
        while left and time.time() - started < give_up_s:
            time.sleep(5)
            try:
                with open(os.path.join(run_dir, 'cars.json')) as f:
                    port_of = {c['car']: c['port'] for c in json.load(f) if not c.get('show')}
                with open(runs_file, newline='') as f:
                    rows = list(csv.reader(f))
                col = rows[0].index('car')
                drove = {int(r[col]) for r in rows[max(before, 1):] if len(r) > col}
            except (OSError, ValueError, KeyError, IndexError):
                continue
            ready = sorted(p for c, p in port_of.items() if c in drove and p in left)
            if ready:
                left -= set(ready)
                try:
                    windows.small(ready, 384, [slot[p] for p in ready])
                except Exception as e:
                    print('the training windows stay their size: %s' % e)
                    return

    threading.Thread(target=work, daemon=True).start()


def map_file(name):
    """The map's file as the game's map command wants it, when Apex knows it."""
    try:
        with open(os.path.join(HERE, 'maps', name, 'info.json'), encoding='utf-8') as f:
            return json.load(f).get('file')
    except (OSError, ValueError):
        return None


def newest_network(runs):
    """The newest network a run has saved: a checkpoint taken while its learning was steady, or
    a best drive's network."""
    found = glob.glob(os.path.join(runs, '*', 'checkpoint.pt')) + glob.glob(os.path.join(runs, '*', 'best*.pt'))
    return max(found, key=os.path.getmtime) if found else None


def main():
    ap = argparse.ArgumentParser(description='Opens the game windows that are missing, starts Apex training in them, opens its dashboard and keeps one window as the show window.')
    ap.add_argument('--map', default='Long Swirly', help='the map the windows train on')
    ap.add_argument('--rover-maps', default='Long Test', help='the second map, for the roving windows')
    ap.add_argument('--rovers', type=int, default=0, help='how many of the last windows rove: drive a second map, which the same driver learns (none unless you say)')
    ap.add_argument('--windows', type=int, default=11, help='how many game windows to use')
    ap.add_argument('--first-port', type=int, default=8500)
    ap.add_argument('--show', type=int, default=None, help='the port of the show window (the lowest open one unless you say)')
    ap.add_argument('--no-show', action='store_true', help='no show window: every window trains')
    ap.add_argument('--from', dest='start_from', default=None, help='the saved network to start from (the newest one unless you say)')
    ap.add_argument('--fresh', action='store_true', help='start from an untrained network')
    ap.add_argument('--name', default=None, help="the run's name (the date and time unless you say)")
    ap.add_argument('--resume', action='store_true', help='carry on the newest run (or the one named) from its checkpoint: same folder, same page')
    ap.add_argument('--speed', type=float, default=20.0)
    ap.add_argument('--rover-speed', type=float, default=40.0)
    ap.add_argument('--dashboard-port', type=int, default=8601)
    ap.add_argument('--profile', default='default', help="ModLoader's profile for the windows it opens")
    ap.add_argument('--no-launch', action='store_true', help='never open a game window: use the ones that are open')
    ap.add_argument('--no-open', action='store_true', help='do not open the dashboard page in the browser')
    ap.add_argument('--no-load', action='store_true', help='never have a window load its map: every window is on its map already')
    ap.add_argument('--yes', action='store_true', help='do not wait for Enter after opening windows')
    ap.add_argument('--big', action='store_true', help='leave the training windows their size (they are made small once their cars drive)')
    args = ap.parse_args()

    page = 'http://localhost:%d/' % args.dashboard_port
    busy = listening()
    if args.dashboard_port in busy:
        print('Something already answers on port %d: Apex is training. Opening its page: %s' % (args.dashboard_port, page))
        if not args.no_open:
            import webbrowser
            webbrowser.open(page)
        return 0
    if args.first_port == 8500 and 8600 in busy:
        print("The first driver's trainer is running (its dashboard is on port 8600), and it uses the same game windows.")
        print('Stop it first, then start this again.')
        return 1

    wanted = list(range(args.first_port, args.first_port + args.windows))
    open_now = [p for p in wanted if p in busy]
    missing = [p for p in wanted if p not in busy]
    print('Game windows open: %s' % (', '.join(map(str, open_now)) or 'none'))
    if not os.path.exists(os.path.join(HERE, 'maps', args.map, 'line.txt')):
        print('Apex has no line for the map %s: see prepare_map.py.' % args.map)
        return 1
    known = bool(map_file(args.map))        # a window can only load a map by itself when its file is known
    load = known and not args.no_load       # a window already on its map is left as it is (see actor.on_map)
    if missing and not args.no_launch:
        print('Opening %d game window%s through ModLoader (ports %s):' % (len(missing), '' if len(missing) == 1 else 's', ', '.join(map(str, missing))))
        if open_windows(missing, args.profile):
            print()
            if known:
                print('In each new window, sign in to the game (pick your profile) and stop at the main menu.')
                print('The windows then load their maps themselves. If a car does not move once its map is')
                print('up, click that window and press Delete once: the dashboard marks such a window "stuck".')
                ask = 'Press Enter here when every window is at the main menu (or already on its map)... '
            else:
                print('In each new window, sign in to the game (pick your profile) and load %s yourself:' % args.map)
                print('Apex does not know the file of that map, so the windows cannot load it themselves.')
                ask = 'Press Enter here when every window is in a race on %s... ' % args.map
            if not args.yes:
                try:
                    input(ask)
                except EOFError:
                    pass
                except KeyboardInterrupt:
                    print()
                    print('Stopped before training started. The game windows stay open: start this again once they are signed in.')
                    return 0
            until = time.time() + 60
            while time.time() < until:
                busy = listening()
                if all(p in busy for p in wanted):
                    break
                time.sleep(2)
    busy = listening()
    open_now = [p for p in wanted if p in busy]
    if not open_now:
        print('No game window is open on ports %d to %d, so there is nothing to train in.' % (wanted[0], wanted[-1]))
        return 1

    rover_maps = args.rover_maps.strip()
    rovers = [p for p in wanted[len(wanted) - args.rovers:] if p in open_now] if rover_maps and args.rovers > 0 else []
    main_ports = [p for p in open_now if p not in rovers]
    show = None
    if not args.no_show:
        show = args.show if args.show is not None else (main_ports[0] if len(main_ports) >= 2 else None)
        if show is not None and show not in open_now:
            print('The show window, %d, is not open: going on without one.' % show)
            show = None
        if show is None and args.show is None:
            print('Too few windows for a show window: all of them train.')
    main_ports = [p for p in main_ports if p != show]
    rovers = [p for p in rovers if p != show]
    if not main_ports:
        print('No window is left to train on %s.' % args.map)
        return 1

    runs = os.path.join(HERE, 'runs')
    start_from = None
    if not args.fresh:
        start_from = args.start_from or newest_network(runs)
        if start_from and not os.path.exists(start_from):
            print('No such network: %s' % start_from)
            return 1
    name = args.name or time.strftime('%Y-%m-%d-%H%M')
    resume = False
    if args.resume:
        last = args.name or newest_run(runs)
        if last and os.path.exists(os.path.join(runs, last, 'checkpoint.pt')):
            name, resume = last, True
            start_from = os.path.join(runs, last, 'checkpoint.pt')
        else:
            print('No run with a checkpoint to carry on%s: starting a new one.' % (' under the name %s' % last if last else ''))
    while os.path.exists(os.path.join(runs, name)) and not args.name and not resume:
        name += 'b'

    print()
    print('Run %s%s' % (name, ', carried on' if resume else ''))
    print('  trains on %s in windows %s' % (args.map, ', '.join(map(str, main_ports))))
    if rovers:
        print('  windows %s rove on %s' % (', '.join(map(str, rovers)), rover_maps))
    print('  show window: %s' % (show if show is not None else 'none'))
    if start_from:
        shown = os.path.abspath(start_from)
        if shown.lower().startswith(HERE.lower() + os.sep):
            shown = shown[len(HERE) + 1:]
        print('  starts from: %s%s' % (shown, time.strftime(', saved %Y-%m-%d %H:%M', time.localtime(os.path.getmtime(start_from)))))
    else:
        print('  starts from: an untrained network')
    print('  dashboard: %s' % page)
    print('  Ctrl-C here stops it: the network is saved and the cars are put back on their start lines.')
    print(flush=True)

    argv = ['train.py', '--map', args.map, '--run', name, '--ports', ','.join(map(str, main_ports)),
            '--speed', '%g' % args.speed, '--dashboard-port', str(args.dashboard_port)]
    if rovers:
        argv += ['--rover', ','.join(map(str, rovers)), '--rover-maps', rover_maps, '--rover-speed', '%g' % args.rover_speed]
    if resume:
        argv += ['--resume']
    elif start_from:
        argv += ['--init', start_from]
    if show is not None:
        argv += ['--show', str(show)]
    if load:
        argv += ['--load']
    if not args.no_open:
        argv += ['--open']
    if not args.big:
        shrink_when_driving(os.path.join(runs, name), main_ports + rovers)
    import train            # training runs in this process, so Ctrl-C reaches it as it always has
    sys.argv = argv
    train.main()
    return 0


if __name__ == '__main__':
    import multiprocessing
    multiprocessing.freeze_support()
    sys.exit(main())
