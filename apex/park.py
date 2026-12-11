"""Park the cars: puts each window's car back on the start line with its controls let go.

A car left in a race with nobody answering keeps its last controls, and can drive itself
over the finish, which ends the race in that window. Run this after stopping a trainer:

    python park.py                 (windows 8500 to 8510)
    python park.py --ports 8500-8504
"""
import argparse
import os
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

from game import Game, STEP   # noqa: E402


def park(port, wait_s=12.0, say=print):
    """True when the window's car was put back on its start line."""
    game = Game(port, timeout=wait_s)
    give_up = threading.Event()
    timer = threading.Timer(wait_s, give_up.set)
    timer.start()
    try:
        if not game.connect(give_up):
            say('window %d: no answer' % port)
            return False
        until = time.time() + wait_s
        while time.time() < until:
            kind, d = game.read()
            if kind == STEP:
                game.restart()
                say('window %d: parked' % port)
                return True
        say('window %d: not in a race' % port)
    except (OSError, EOFError, ValueError) as e:
        say('window %d: %s' % (port, e if str(e) else type(e).__name__))
    finally:
        timer.cancel()
        game.close()
    return False


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--ports', default='8500-8510')
    args = ap.parse_args()
    ports = []
    for part in args.ports.split(','):
        if '-' in part:
            a, b = part.split('-')
            ports.extend(range(int(a), int(b) + 1))
        else:
            ports.append(int(part))
    threads = [threading.Thread(target=park, args=(p,)) for p in ports]
    for t in threads:
        t.start()
    for t in threads:
        t.join()


if __name__ == '__main__':
    main()
