"""The show window: one game window that plays a run's best drive back, over and over, at
normal speed and with the picture on, while the other windows train without one.

Training starts it when given --show (see train.py), and the all-in-one, start.py, does that
for you. By hand, for a run that has ended, in a window that is in a race on the map:

    python show.py --run general-v9 --map "Long Swirly" --port 8502

It plays the drive back. Training keeps the controls of each map's best drive, and the race
time each was given at, in the run's "best <map>.trace.json". The show window gives the game
the same controls at the same race times, and the game drives the run again itself. After each
playback it says whether the game repeated the drive. When training keeps a better drive, the
window moves to it at the start of its next run.

If the game does not repeat a drive, twice running, the window makes its own drives from then
on. The run's network, which is the driver that made the drive, drives one run in this window;
the best drive it has made here is played back on the next; and so on in turn. In the first run
in the real game (2026-12-10) this is what happened: a lap driven at 20 times speed, played back
here at normal speed, left the road at 1,235 m, the same way both times. A run from before the
show window has no controls on file: by hand, its saved best network drives the window.

It never loads a map unless told to (--load): the window is used as it is."""
import argparse
import json
import os
import queue
import struct
import sys
import threading
import time
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import numpy as np   # noqa: E402
import torch         # noqa: E402

from actor import AXES_FILE, Playback, episode, load_map, on_map   # noqa: E402
from config import N_ACTIONS, OBS_DIM, Config   # noqa: E402
from features import AxisVote   # noqa: E402
from game import STEP, Game   # noqa: E402
from model import IQN, act_taus, fit_inputs   # noqa: E402
from track import Line   # noqa: E402


def outcome(d):
    """A drive in words, from its record or from a run's result."""
    if d.get('reason') == 'finish' and d.get('finish_time'):
        return 'finished in %.2f s' % d['finish_time']
    return 'reached %.0f m in %.1f s' % (d.get('progress') or 0.0, d.get('race_time') or 0.0)


def parts_at(drive_t, play_t, m):
    """The mark along the road (m) where a playback first ran at another time than the drive it
    was given the controls of."""
    for i, (a, b) in enumerate(zip(drive_t, play_t)):
        if abs(a - b) > 0.025:
            return i * m
    return min(len(drive_t), len(play_t)) * m


def same_drive(drive, st):
    """True when a playback ended the way the drive it plays back did."""
    if drive.get('reason') == 'finish':
        return st['reason'] == 'finish' and abs(st['finish_time'] - drive['finish_time']) < 0.005
    return st['reason'] == drive.get('reason') and abs(st['progress'] - (drive.get('progress') or 0.0)) < 2.0


def run_show(port, cfg, entry, w_q, stop, run_dir, load=False, speed=1.0, net_file=None):
    """The show window's process. entry: the map (name, line, file). w_q: the learner's newest
    weights, or None with no training going on (then net_file, a saved network, is the driver)."""
    name = entry['name']
    trace_file = os.path.join(run_dir, 'best %s.trace.json' % name)
    status_file = os.path.join(run_dir, 'show.json')
    status = dict(port=port, map=name, state='waiting', text='', clock='', playbacks=0, mode='playback', drive=None, last=None)
    log = open(os.path.join(run_dir, 'show.log'), 'a')

    def say(text, state=None):
        row = '[show, port %d] %s' % (port, text)
        print(row, flush=True)
        log.write(time.strftime('%H:%M:%S ') + row + '\n')
        log.flush()
        status.update(text=text, clock=time.strftime('%H:%M:%S'))
        if state:
            status['state'] = state
        try:                              # for the dashboard's row of this window
            with open(status_file + '.tmp', 'w') as f:
                json.dump(status, f)
            os.replace(status_file + '.tmp', status_file)
        except OSError:
            pass

    def wait(game, seconds):
        """Leaves the car alone on its start line for a while."""
        until = time.time() + seconds
        while time.time() < until and not stop.is_set():
            if game.read()[0] == STEP:
                game.let_go()

    game = None
    try:
        torch.set_num_threads(1)
        line = Line(entry['line'])
        net = IQN(OBS_DIM, N_ACTIONS, cfg.hidden, cfg.tau_embed)
        net.eval()
        have_net = False
        net_seen = 0.0
        taus = act_taus(cfg.act_tau)
        rows = None
        if os.path.exists(AXES_FILE):
            with open(AXES_FILE) as f:
                rows = json.load(f).get('rows')
        axis = AxisVote(rows)
        rng = np.random.default_rng(0)
        game = Game(port)
        drive = play = None
        seen = 0.0            # the best drive's file as it was when last read
        misses = 0            # playbacks running that did not repeat the drive
        repeats = True        # the game repeats training's drives in this window, until it has shown otherwise
        own = own_play = own_key = None       # the best drive the network has made in this window, and its controls
        own_misses = turn = 0
        own_ok = True
        frozen = 0
        fresh = True
        checked = False
        told = ''
        while not stop.is_set():
            try:
                if fresh:
                    if game.sock is None:
                        if not game.connect(stop):
                            break
                        game.command('set speed %g' % speed)
                        game.command('set draw_game true')
                        say('connected: this window shows the best drive on %s' % name)
                    asked = False
                    while not checked and not stop.is_set():
                        if on_map(game, line):
                            checked = True
                        elif load and entry.get('file') and not asked:
                            asked = True
                            load_map(game, entry['file'], stop, say)
                        else:
                            if told != 'map':
                                told = 'map'
                                say('this window is not in a race on %s: load that map in it' % name, 'waiting')
                            wait(game, 6.0)
                    if stop.is_set():
                        break
                    game.read_step(stop)
                    game.restart()
                    fresh = False

                w = None
                if w_q is not None:
                    try:
                        while True:
                            w = w_q.get_nowait()
                    except queue.Empty:
                        pass
                if w is not None:                 # training's newest averaged network
                    net.load_state_dict({k: torch.from_numpy(v) for k, v in w['steady'].items()})
                    have_net = True
                elif w_q is None and net_file:
                    try:
                        m = os.path.getmtime(net_file)
                        if m != net_seen:
                            ck = torch.load(net_file, map_location='cpu')
                            net.load_state_dict(fit_inputs(ck.get('steady', ck['net']), OBS_DIM))
                            net_seen, have_net = m, True
                    except (OSError, RuntimeError, EOFError, KeyError):
                        pass

                try:
                    m = os.path.getmtime(trace_file)
                except OSError:
                    m = 0.0
                if m and m != seen:
                    try:
                        with open(trace_file, encoding='utf-8') as f:
                            doc = json.load(f)
                    except (OSError, ValueError):
                        doc = None                # being written: read it on the next run
                    if doc is not None:
                        seen = m
                        if doc.get('a') and doc.get('at'):
                            # misses are counted across drives: while better drives keep coming, each gets
                            # one try, and two that fail running settle that this window does not repeat them
                            drive, play = doc, Playback(doc['a'], doc['at'])
                            status['drive'] = dict(reason=doc.get('reason'), finish_time=doc.get('finish_time'),
                                                   progress=doc.get('progress'), race_time=doc.get('race_time'))
                            told = ''
                            if repeats:
                                say('now playing back the best drive: %s' % outcome(doc), 'showing')
                        elif drive is None and told != 'old':
                            told = 'old'
                            say('the best drive on file was kept without its controls, so it cannot be played back', 'waiting')

                # What this run is. Training's best drive is played back for as long as the game repeats
                # such drives in this window. When it does not (they are driven at many times this
                # window's speed), the window makes its own: the network drives one run, and the best
                # drive it has made in this window, at this window's speed, is played back on the next.
                if repeats and drive is not None and misses < 2:
                    mode = 'playback'
                elif have_net and (drive is not None or w_q is None):
                    mode = 'own' if own is not None and own_ok and turn % 2 else 'network'
                else:
                    # nothing to show yet: the car waits on its start line, and the file is looked at again
                    if drive is None and told not in ('none', 'old'):
                        told = 'none'
                        say('no best drive yet: waiting for the first one', 'waiting')
                    wait(game, 2.0)
                    fresh = True
                    continue

                status['mode'] = mode
                result, reason = episode(game, line, net, taus, cfg, 0.0, rng, axis, True, trace=True,
                                         replay=play if mode == 'playback' else own_play if mode == 'own' else None)
                if reason == 'lost':
                    say('the window left the race; waiting for it', 'waiting')
                    fresh = True
                    continue
                if result is None:
                    continue
                st = result[0]
                if st['reason'] == 'stall' and st['progress'] < 1.0:
                    frozen += 1                   # the car ignores the controls: seen after a map load
                    if frozen >= 3:
                        say('the car is not moving: click this window and press Delete', 'stuck')
                        wait(game, 20.0)
                        fresh = True
                    continue
                frozen = 0
                status['playbacks'] += 1
                status['last'] = dict(reason=st['reason'], finish_time=st['finish_time'], progress=st['progress'],
                                      race_time=st['race_time'])
                if mode == 'playback':
                    if same_drive(drive, st):
                        misses = 0
                        say('played back: %s, as it was driven' % outcome(st), 'showing')
                    else:
                        misses += 1
                        tr = st.get('trace') or {}
                        say('played back: %s; the drive itself %s (the two part at %d m)' % (
                            outcome(st), outcome(drive), parts_at(drive.get('t') or [], tr.get('t') or [], tr.get('m') or 20)), 'showing')
                        if misses >= 2:
                            repeats = False
                            say("the game does not repeat training's drives from their controls in this window: %s" % (
                                'from here on the network drives it, and its own best drive is played back in between' if have_net
                                else 'waiting for a network to drive it'), 'showing' if have_net else 'waiting')
                elif mode == 'network':
                    turn += 1
                    tr = st.get('trace') or {}
                    key = (0, st['finish_time']) if st['reason'] == 'finish' else (1, -st['progress'])
                    if tr.get('a') and (own is None or key < own_key):
                        own_key = key
                        own = dict(reason=st['reason'], finish_time=st['finish_time'], progress=st['progress'], race_time=st['race_time'],
                                   t=tr.get('t') or [])
                        own_play, own_misses = Playback(tr['a'], tr['at']), 0
                        say('driven by the network: %s, the best in this window so far' % outcome(st), 'showing')
                    else:
                        say('driven by the network: %s%s' % (outcome(st), '; the best here %s' % outcome(own) if own else ''), 'showing')
                else:
                    turn += 1
                    if same_drive(own, st):
                        own_misses = 0
                        say("played back this window's best drive: %s, as it was driven" % outcome(st), 'showing')
                    else:
                        own_misses += 1
                        tr = st.get('trace') or {}
                        say("played back this window's best drive: %s; the drive itself %s (the two part at %d m)" % (
                            outcome(st), outcome(own), parts_at(own.get('t') or [], tr.get('t') or [], tr.get('m') or 20)), 'showing')
                        if own_misses >= 2:
                            own_ok = False
                            say("the game does not repeat this window's own drive either: the network drives every run from here on", 'showing')
            except (OSError, struct.error, EOFError) as e:
                if stop.is_set():
                    break
                say('lost the window (%s); connecting again' % (e if str(e) else type(e).__name__), 'waiting')
                game.close()
                fresh = True
                time.sleep(3)
    except KeyboardInterrupt:
        pass
    except Exception:
        say(traceback.format_exc(), 'waiting')
    finally:
        if game is not None:
            game.close()
        try:        # leave the car on its start line, like the training cars
            from park import park
            park(port, say=lambda text: None)
        except BaseException:
            pass
        say('stopped', 'stopped')


def main():
    ap = argparse.ArgumentParser(description="Plays a run's best drive back in one game window, at normal speed with the picture on.")
    ap.add_argument('--run', default=None, help='the name of a run in the runs folder')
    ap.add_argument('--run-dir', default=None, help="or the run's folder itself")
    ap.add_argument('--map', required=True)
    ap.add_argument('--port', type=int, default=8500)
    ap.add_argument('--speed', type=float, default=1.0)
    ap.add_argument('--load', action='store_true', help='have the window load the map if it is not on it')
    ap.add_argument('--net', default=None, help="a saved network to drive the window if the game does not repeat the drive (the run's best one unless you say)")
    args = ap.parse_args()
    run_dir = args.run_dir or (os.path.join(HERE, 'runs', args.run) if args.run else None)
    if not run_dir or not os.path.isdir(run_dir):
        sys.exit('no such run: give --run NAME or --run-dir FOLDER')
    map_dir = os.path.join(HERE, 'maps', args.map)
    if not os.path.exists(os.path.join(map_dir, 'line.txt')):
        sys.exit('no line for map %s' % args.map)
    info = {}
    if os.path.exists(os.path.join(map_dir, 'info.json')):
        with open(os.path.join(map_dir, 'info.json'), encoding='utf-8') as f:
            info = json.load(f)
    entry = dict(name=args.map, line=os.path.join(map_dir, 'line.txt'), file=info.get('file'))
    net_file = args.net or os.path.join(run_dir, 'best %s.pt' % args.map)
    print('Ctrl-C ends it and puts the car back on its start line', flush=True)
    # in this thread, as the training cars run theirs: Ctrl-C then ends the run in hand and parks the car
    run_show(args.port, Config(), entry, None, threading.Event(), run_dir, args.load, args.speed, net_file)


if __name__ == '__main__':
    main()
