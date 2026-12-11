"""Drives a saved network in one game window, at normal speed with the picture on, so
you can watch it. It drives its best every run and prints the times, and takes the
network again whenever training saves a better one.

    python drive.py --map "Long Swirly" --net runs/swirly-v1/best.pt --port 8510"""
import argparse
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import numpy as np   # noqa: E402
import torch         # noqa: E402

from actor import AXES_FILE, episode, load_map   # noqa: E402
from config import N_ACTIONS, OBS_DIM, Config   # noqa: E402
from features import AxisVote   # noqa: E402
from game import Game   # noqa: E402
from model import IQN, act_taus, fit_inputs   # noqa: E402
from track import Line   # noqa: E402


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--map', required=True)
    ap.add_argument('--net', required=True)
    ap.add_argument('--port', type=int, default=8510)
    ap.add_argument('--speed', type=float, default=1.0)
    ap.add_argument('--runs', type=int, default=0, help='stop after this many runs (0: keep going)')
    ap.add_argument('--load', action='store_true', help='have the window load the map first')
    ap.add_argument('--no-draw', action='store_true', help='leave the picture off (faster)')
    args = ap.parse_args()
    cfg = Config()
    line = Line(os.path.join(HERE, 'maps', args.map, 'line.txt'))
    net = IQN(OBS_DIM, N_ACTIONS, cfg.hidden, cfg.tau_embed)
    net.eval()
    loaded = [0.0]

    def load():
        """Takes the saved network again whenever its file has changed."""
        try:
            m = os.path.getmtime(args.net)
            if m == loaded[0]:
                return
            ck = torch.load(args.net, map_location='cpu')
            net.load_state_dict(fit_inputs(ck.get('steady', ck['net']), OBS_DIM))
            loaded[0] = m
            if 'time' in ck:
                print('driving the network that finished in %.2f s in training' % ck['time'], flush=True)
        except (OSError, RuntimeError, EOFError, KeyError) as e:
            if not loaded[0]:
                print('waiting for %s (%s)' % (args.net, type(e).__name__), flush=True)

    load()
    torch.set_num_threads(1)
    rows = None
    if os.path.exists(AXES_FILE):
        with open(AXES_FILE) as f:
            rows = json.load(f).get('rows')
    axis = AxisVote(rows)
    game = Game(args.port)
    game.connect()
    game.command('set speed %g' % args.speed)
    game.command('set draw_game %s' % ('false' if args.no_draw else 'true'))
    if args.load:
        with open(os.path.join(HERE, 'maps', args.map, 'info.json'), encoding='utf-8') as f:
            load_map(game, json.load(f)['file'], None, print)
    game.read_step()
    game.restart()
    rng = np.random.default_rng(0)
    n = 0
    while not args.runs or n < args.runs:
        load()
        result, reason = episode(game, line, net, act_taus(cfg.act_tau), cfg, 0.0, rng, axis, True)
        n += 1
        if result is None:
            print('run %d: %s' % (n, reason), flush=True)
            game.read_step()
            game.restart()
            continue
        st = result[0]
        if st['reason'] == 'finish':
            print('run %d: finished in %.2f s (%d wall touches, top %.0f km/h)' % (n, st['finish_time'], st['wall_hits'], st['top_kmh']), flush=True)
        else:
            print('run %d: %s at %.0f m after %.1f s' % (n, st['reason'], st['progress'], st['race_time']), flush=True)


if __name__ == '__main__':
    main()
