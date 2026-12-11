"""One car: drives one game window with the newest network, and sends everything that
happened to the learner. Each window runs one of these in its own process."""
import bisect
import json
import math
import os
import queue
import struct
import time
import traceback

import numpy as np
import torch

from config import ACTIONS, GAS_STRAIGHT, N_ACTIONS, OBS_DIM, RANDOM_PEDAL_P, TRACE_M
from features import AxisVote, observe
from game import STEP, Game
from model import IQN, act_taus
from track import Line

TERMINAL = ('offline', 'stall', 'slow')   # the run is over and worth nothing more
AXES_FILE = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'axes.json')


def random_action(rng):
    return int(rng.choice(4, p=RANDOM_PEDAL_P)) * 5 + int(rng.integers(5))


def n_step(obs, act, rew, terminal, gamma, n):
    """Turns one run into training rows: state, action, the next n rewards summed, the
    state n decisions on, and how much that state's value still counts."""
    T = len(act)
    all_obs = np.stack(obs)                       # T + 1 states
    rew = np.asarray(rew, dtype=np.float32)
    ret = np.zeros(T, dtype=np.float32)
    for k in range(min(n, T)):
        ret[:T - k] += (gamma ** k) * rew[k:]
    m = np.minimum(n, T - np.arange(T))
    disc = (gamma ** m).astype(np.float32)
    if terminal:
        disc[np.arange(T) + m == T] = 0.0
    return all_obs[:T], np.asarray(act, dtype=np.int64), ret, all_obs[np.arange(T) + m], disc


class Playback:
    """A recorded drive's controls: the action that was in force at each race time."""

    def __init__(self, actions, at_ms):
        n = min(len(actions), len(at_ms))
        self.actions, self.at_ms = list(actions[:n]), list(at_ms[:n])

    def action(self, race_ms, now):
        i = bisect.bisect_right(self.at_ms, race_ms) - 1
        return self.actions[i] if i >= 0 else now


def episode(game, line, net, taus, cfg, eps, rng, axis, trained, paced=None, explore_from=0.0, trace=False, replay=None):
    """Drives one run from the start. The window has just been told to restart. With `paced` (a
    factor), the pedals are taken over wherever the car is faster than the record run times it.
    With `replay` (a Playback), no network drives: the car is given a recorded drive's controls
    at the race times they were given, which is how the show window plays a best drive back."""
    obs_l, act_l, rew_l, at_l = [], [], [], []
    s = mark_s = mark_t = t = 0.0
    tr_t, tr_v = [], []
    prev_rot = None
    heading = [0.0, 1.0]
    a = GAS_STRAIGHT
    prev_action = (0.0, 0.0, 0.0)
    hold = k = wall_hits = 0
    wall = False
    top = 0.0
    reason = None
    finish_time = 0.0
    dt = cfg.step_ms / 1000.0
    max_time = cfg.max_time(line.length)
    started = time.perf_counter()
    while True:
        kind, d = game.read()
        if kind != STEP:
            reason = 'lost'
            break
        if d[5] & 512:
            wall = True
        rot = d[12:21]
        if k % cfg.skip:
            if replay is not None:
                a = replay.action(d[0], a)
            st = ACTIONS[a]
            game.drive(st[0], st[1], st[2])
            prev_rot = rot
            k += 1
            continue
        t = d[0] / 1000.0
        x, z = d[6], d[8]
        vel = d[9:12]
        axis.see(vel[0], vel[2], rot)
        s_new, dist = line.project(x, z, s)
        if obs_l:
            rew_l.append(max(-8.0, min(12.0, s_new - s)) * cfg.reward_per_m)
            if d[3]:
                reason = 'finish'
                finish_time = d[4] / 1000.0
            elif dist > cfg.off_line_m:
                reason = 'offline'
            elif t > cfg.slow_after_s and s_new < cfg.slow_speed * t:
                reason = 'slow'
            elif t > max_time:
                reason = 'timeout'
            elif s_new > mark_s + cfg.stall_gain_m:
                mark_s, mark_t = s_new, t
            elif t - mark_t > cfg.stall_s:
                reason = 'stall'
        s = s_new
        if trace:                                 # the race time and speed when the car first reached each mark
            while s >= len(tr_t) * TRACE_M:
                tr_t.append(round(t, 2))
                tr_v.append(round(math.sqrt(vel[0] * vel[0] + vel[1] * vel[1] + vel[2] * vel[2]) * 3.6))
        obs = observe(line, s, x, d[7], z, vel, rot, prev_rot, dt, d[5], wall, prev_action, axis.rows, heading)
        obs_l.append(obs)
        if wall:
            wall_hits += 1
        wall = False
        speed = math.sqrt(vel[0] * vel[0] + vel[1] * vel[1] + vel[2] * vel[2])
        top = max(top, speed)
        if reason is not None:
            game.restart()
            break
        if replay is not None:
            a = replay.action(d[0], a)
        elif hold > 0:
            hold -= 1
        elif not trained or (s >= explore_from and rng.random() < eps):
            a = random_action(rng)
            # mostly a tap; one time in four it is held for 0.3 to 1.6 s, so the cars also find out
            # what a long lift or a long brake does (slowing for a crest is never found by taps)
            hold = int(rng.integers(8, 40)) if rng.random() < cfg.long_hold_p else int(rng.geometric(0.5)) - 1
        else:
            with torch.no_grad():
                a = int(net.q_values(torch.from_numpy(obs).unsqueeze(0), taus).argmax(1))
        if paced is not None and s >= explore_from:
            # the slowest the record run went over the next 1.2 s of road at this speed (never under 90 km/h)
            ahead = np.arange(0.0, max(speed, 10.0) * 1.2 + 6.0, 6.0)
            limit = max(float(line.pace(s + ahead).min()) * paced, 25.0)
            if speed > limit * 1.08:
                a = 2 * 5 + min(max(a % 5, 1), 3)     # brake, with half steering at most: full lock under brakes spins the car
            elif speed > limit:
                a = 1 * 5 + a % 5                     # lift, with its own steering
        act_l.append(a)
        at_l.append(d[0])
        st = ACTIONS[a]
        prev_action = (st[0], float(st[1]), float(st[2]))
        game.drive(st[0], st[1], st[2])
        prev_rot = rot
        k += 1

    if reason == 'lost' and act_l:
        act_l.pop()                               # its outcome was never seen
    T = len(act_l)
    if T < 1:
        return None, reason
    wall_s = time.perf_counter() - started
    stats = dict(steps=T, race_time=round(t, 2), progress=round(s, 1), reason=reason,
                 finish_time=finish_time, wall_hits=wall_hits, top_kmh=round(top * 3.6, 1),
                 decisions_per_s=round(T / max(wall_s, 1e-6), 1))
    if trace:
        stats['trace'] = dict(m=TRACE_M, t=tr_t, kmh=tr_v, a=[int(v) for v in act_l], at=[int(v) for v in at_l[:T]])
    return (stats,) + n_step(obs_l, act_l, rew_l, reason in TERMINAL, cfg.gamma, cfg.n_step), reason


def moves_under_gas(game, seconds=1.2, meters=1.0):
    """Holds the gas, straight, from the start line the window has just been sent back to. True
    when the car leaves its place, False when it stands there all the same (a car that ignores the
    controls), None when the window leaves the race. The window is told to restart at the end."""
    st = ACTIONS[GAS_STRAIGHT]
    x0 = z0 = t0 = None
    while True:
        kind, d = game.read()
        if kind != STEP:
            return None
        if x0 is None:
            x0, z0, t0 = d[6], d[8], d[0]
        moved = math.hypot(d[6] - x0, d[8] - z0) > meters
        if moved or d[0] - t0 > seconds * 1000:
            game.restart()
            return moved
        game.drive(st[0], st[1], st[2])


def load_map(game, map_file, stop, say):
    """Has the window load a map with TMInterface's map command, and waits for its race."""
    game.command('map "%s"' % map_file)
    say('loading %s' % map_file)
    left = False
    started = time.time()
    while time.time() - started < 90 and not (stop is not None and stop.is_set()):
        kind, d = game.read()
        if kind != STEP:
            left = True                 # out of the old race: loading, or the menus
        elif left or time.time() - started > 20:
            game.restart()
            return True
        else:
            game.let_go()               # still the race it was in
    say('the map did not load')
    return False


def on_map(game, line, wait_s=4.0):
    """True when the window is already in a race on this map: its car, put back on the start line,
    stands where the line begins. A map is only loaded when it has to be, because a window that
    is not in front on the screen comes back from a load with a car that ignores the controls."""
    until = time.time() + wait_s
    restarted = False
    while time.time() < until:
        kind, d = game.read()
        if kind != STEP:
            continue
        if not restarted:
            game.restart()
            restarted = True
            continue
        x0, z0 = line.at(np.array([0.0]))
        game.let_go()
        return math.hypot(d[6] - float(x0[0]), d[8] - float(z0[0])) < 8.0
    return False


def run_actor(idx, port, cfg, maps, opts, out_q, w_q, stop, run_dir):
    """One game window. maps is a list of dicts (name, line, file): with more than one, the window
    moves on to the next every cfg.rotate_s seconds. opts: eps, greedy_every, speed, load."""
    eps, greedy_every, speed = opts['eps'], opts.get('greedy_every', 0), opts.get('speed', cfg.speed)
    cur = 0
    map_name = maps[cur]['name']
    need_load = bool(opts.get('load')) or len(maps) > 1
    switch_at = None
    log = open(os.path.join(run_dir, 'car_%d.log' % idx), 'a')

    def say(text):
        row = '[car %d, port %d] %s' % (idx, port, text)
        print(row, flush=True)
        log.write(time.strftime('%H:%M:%S ') + row + '\n')
        log.flush()

    try:
        torch.set_num_threads(1)
        if opts.get('first_in_line'):       # the one car on a map answers its window ahead of the rest
            try:
                import ctypes
                k32 = ctypes.windll.kernel32
                k32.GetCurrentProcess.restype = ctypes.c_void_p
                k32.SetPriorityClass.argtypes = (ctypes.c_void_p, ctypes.c_uint32)
                k32.SetPriorityClass(k32.GetCurrentProcess(), 0x00000080)
            except Exception:
                pass
        rng = np.random.default_rng((os.getpid() * 7919 + idx) & 0xffffffff)
        lines = {m['name']: Line(m['line']) for m in maps}
        line = lines[map_name]
        net = IQN(OBS_DIM, N_ACTIONS, cfg.hidden, cfg.tau_embed)
        net.eval()
        steady = IQN(OBS_DIM, N_ACTIONS, cfg.hidden, cfg.tau_embed)    # the averaged network, for best-effort runs
        steady.eval()
        taus = act_taus(cfg.act_tau)
        rows = None
        if os.path.exists(AXES_FILE):
            with open(AXES_FILE) as f:
                rows = json.load(f).get('rows')
        axis = AxisVote(rows)
        version = 0
        game = Game(port)
        solved = ()           # the maps the best-driving car now finishes, by the learner's count
        reaches = {}          # how far its best-effort drives get on each map, in metres (their median)
        fresh = True          # the window has to be found, or found again, and restarted
        frozen = stood = 0
        placed = False        # the window has been found on its map
        runs = 0
        while not stop.is_set():
            try:
                if fresh:
                    if game.sock is None:
                        if not game.connect(stop):
                            break
                        game.command('set speed %g' % speed)
                        game.command('set draw_game false')
                        say('connected, on %s (explores %.1f%% of the time)' % (map_name, eps * 100))
                        if need_load:
                            if on_map(game, line):
                                say('already on %s' % map_name)
                            else:
                                load_map(game, maps[cur]['file'], stop, say)
                            need_load = False     # once: a window found again keeps its map
                            switch_at = time.time() + cfg.rotate_s
                        elif not placed and not on_map(game, line):
                            # Apex has no file for this map (the game's own maps), so the window
                            # cannot load it: it is loaded by hand. Until then the window shows its
                            # picture at normal speed, so its menus can be used, and the car waits.
                            game.command('set speed 1')
                            game.command('set draw_game true')
                            say('this window is not in a race on %s: load that map in it by hand, and the car starts by itself' % map_name)
                            while not stop.is_set() and not on_map(game, line):
                                until = time.time() + 5.0
                                while time.time() < until and not stop.is_set():
                                    if game.read()[0] == STEP:
                                        game.let_go()
                            if stop.is_set():
                                break
                            game.command('set speed %g' % speed)
                            game.command('set draw_game false')
                            say('now on %s: driving' % map_name)
                        placed = True
                    game.read_step(stop)
                    game.restart()
                    fresh = False
                w = None
                try:
                    while True:
                        w = w_q.get_nowait()
                except queue.Empty:
                    pass
                if w is not None:
                    net.load_state_dict({k: torch.from_numpy(v) for k, v in w['state'].items()})
                    steady.load_state_dict({k: torch.from_numpy(v) for k, v in w['steady'].items()})
                    version = w['version']
                    solved = w.get('solved', ())
                    reaches = w.get('reach', {})
                if len(maps) > 1 and switch_at is not None and time.time() > switch_at:
                    cur = (cur + 1) % len(maps)
                    map_name = maps[cur]['name']
                    line = lines[map_name]
                    say('moving to %s' % map_name)
                    load_map(game, maps[cur]['file'], stop, say)
                    switch_at = time.time() + cfg.rotate_s
                    frozen = 0
                decided = axis.decided
                runs += 1
                run_eps = 0.0 if greedy_every and runs % greedy_every == 0 else eps
                paced = None
                explore_from = 0.0
                use_eps = run_eps
                if run_eps > 0 and version > 0:
                    done = map_name in solved
                    top = line.length if done else reaches.get(map_name, 0.0)
                    if not done and line.v is not None and rng.random() < cfg.paced_p:
                        paced = float(rng.uniform(*cfg.paced_factor))
                        explore_from = float(rng.uniform(max(0.0, top - cfg.paced_back_m), max(0.0, top - cfg.paced_short_m)))
                        use_eps = run_eps * 0.3       # few random actions: the pacing is the thing being tried
                    elif rng.random() < cfg.explore_from_p:
                        explore_from = float(rng.uniform(0.0, top))
                result, reason = episode(game, line, steady if run_eps == 0 else net, taus, cfg, use_eps, rng, axis,
                                         version > 0, paced=paced, explore_from=explore_from, trace=run_eps == 0)
                if axis.decided and not decided:
                    say('rotation matrix: the car\'s axes are its %s' % ('rows' if axis.rows else 'columns'))
                    try:
                        with open(AXES_FILE, 'w') as f:
                            json.dump({'rows': bool(axis.rows)}, f)
                    except OSError:
                        pass
                if reason == 'lost':
                    say('the window left the race; waiting for it')
                    fresh = True
                if result is None:
                    continue
                stats = result[0]
                if stats['reason'] == 'stall' and stats['progress'] < 1.0:
                    # The car stood on its start line. Either the window's car ignores the controls
                    # (seen after a map load), and then the run teaches nothing; or the driver chose
                    # not to pull away, and that run is worth learning from like any other: thrown
                    # away, nothing would ever teach the driver that standing there earns nothing.
                    # Holding the gas for a moment tells the two apart.
                    moved = moves_under_gas(game)
                    if moved is None:
                        say('the window left the race; waiting for it')
                        fresh = True
                        continue
                    if not moved:
                        frozen += 1
                        if frozen >= 2:
                            # Leave the race running untouched for a while (longer each time, up to
                            # five minutes), then try the gas again. Delete pressed in the window
                            # ends it at once.
                            quiet = min(20.0 * 2 ** (frozen - 2), 300.0)
                            if frozen == 2:
                                game.command('set speed 1')
                            say('the car is not moving under the gas; leaving it alone for %.0f s (Delete pressed in its window frees it)' % quiet)
                            until = time.time() + quiet
                            seen_t = None
                            while time.time() < until and not stop.is_set():
                                kind, d = game.read()
                                if kind != STEP:
                                    continue
                                game.let_go()
                                if seen_t is not None and d[0] < seen_t - 200:
                                    # the race clock went back: Delete was pressed in the window, so no need to wait the time out
                                    say('the race was started again in the window: trying the car now')
                                    break
                                seen_t = d[0]
                            game.read_step(stop)
                            game.restart()
                        continue
                    stood += 1
                    if stood in (1, 10, 100, 1000):
                        say('the car stood on its start line though the window answers the gas: the driver\'s own choice, kept as a run (%d so far)' % stood)
                if frozen >= 2:
                    say('the car is driving again')
                    game.command('set speed %g' % speed)
                frozen = 0
                stats.update(car=idx, map=map_name, eps=run_eps, version=version, paced=round(paced, 2) if paced else 0,
                             explore_from=round(explore_from))
                out_q.put(('ep',) + result)
            except (OSError, struct.error, EOFError) as e:
                say('lost the window (%s); connecting again' % (e if str(e) else type(e).__name__))
                game.close()
                fresh = True
                time.sleep(3)
    except KeyboardInterrupt:
        pass                      # Ctrl-C in the trainer's console reaches the cars too
    except Exception:
        say(traceback.format_exc())
    finally:
        game_close = locals().get('game')
        if game_close is not None:
            game_close.close()
        try:        # leave the car on its start line: left driving, it can end the window's race
            from park import park
            park(port, say=lambda text: None)
        except BaseException:
            pass
