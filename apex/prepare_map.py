"""Brings a map into apex/maps from the project's track folder.

Reused, not rebuilt: the project's own importer already turns a map or a replay into a
line through the map (tracks/<map>/route.txt) and reads the record's time (wr.txt). This
copies the line and notes the times to beat.

    python prepare_map.py "Long Swirly"      (or no name, for every track there is)"""
import json
import math
import os
import shutil
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
TRACKS = os.path.join(os.path.dirname(HERE), 'tracks')


def first_value(path, key):
    if not os.path.exists(path):
        return None
    with open(path, encoding='utf-8', errors='replace') as f:
        for row in f:
            p = row.split(None, 1)
            if len(p) == 2 and p[0] == key:
                return p[1].strip()
    return None


CHALLENGES = os.path.join(os.path.expanduser('~'), 'Documents', 'TrackMania', 'Tracks', 'Challenges')


def map_file(name):
    """The map's file under the game's Challenges folder, as TMInterface's map command takes it."""
    for root, _, files in os.walk(CHALLENGES):
        for f in files:
            if f.lower() == (name + '.Challenge.Gbx').lower():
                return os.path.relpath(os.path.join(root, f), CHALLENGES)
    return None


def heights(name, dst):
    """Writes height.txt and pace.txt: the road's height and the record run's speed at each point
    of the line, read off the record run (wr.txt holds its position every tenth of a second).
    Needs numpy; without it, neither."""
    try:
        import numpy as np
        from track import Line
    except ImportError:
        return 'no heights (this Python has no numpy)'
    out = os.path.join(dst, 'height.txt')
    pace = os.path.join(dst, 'pace.txt')
    for old in (out, pace):
        if os.path.exists(old):
            os.remove(old)
    rows = []
    with open(os.path.join(TRACKS, name, 'wr.txt'), encoding='utf-8', errors='replace') as f:
        for row in f:
            p = row.split()
            if len(p) == 4 and p[0][0] in '0123456789':
                rows.append([float(v) for v in p])
    if len(rows) < 10:
        return 'no heights (no record run)'
    line = Line(os.path.join(dst, 'line.txt'))
    s, far, ss, ys, vs, ts = 0.0, 0.0, [], [], [], []
    last = None
    for t, x, y, z in rows:                    # follow the run along the line
        s_new, dist = line.project(x, z, s, back=30.0, ahead=150.0)
        v = None
        if last is not None and t > last[0]:
            v = math.sqrt((x - last[1]) ** 2 + (y - last[2]) ** 2 + (z - last[3]) ** 2) / (t - last[0])
        last = (t, x, y, z)
        if s_new > s:
            ss.append(s_new)
            ys.append(y)
            vs.append(v if v is not None else 0.0)
            ts.append(t)
            s = s_new
            far = max(far, dist)
    h = np.interp(line.s, ss, ys)
    np.savetxt(out, h, fmt='%.2f')
    # the record run's speed along the line, evened out over three of its samples
    vs = np.convolve(np.pad(np.asarray(vs), 1, mode='edge'), np.ones(3) / 3.0, mode='valid')
    v = np.interp(line.s, ss, vs)
    np.savetxt(pace, v, fmt='%.2f')
    # and its race time there, which the dashboard sets the drives' times against
    np.savetxt(os.path.join(dst, 'rectime.txt'), np.interp(line.s, ss, ts), fmt='%.2f')
    return 'heights %.1f to %.1f m, record pace up to %.0f km/h (record run within %.0f m of the line, to %.0f of %.0f m)' % (
        h.min(), h.max(), v.max() * 3.6, far, s, line.length)


def prepare(name):
    src = os.path.join(TRACKS, name)
    line = os.path.join(src, 'route.txt')
    if not os.path.exists(line):
        print('%s: no route.txt in %s' % (name, src))
        return False
    dst = os.path.join(HERE, 'maps', name)
    os.makedirs(dst, exist_ok=True)
    shutil.copyfile(line, os.path.join(dst, 'line.txt'))
    record = first_value(os.path.join(src, 'wr.txt'), 'time')
    current = first_value(os.path.join(src, 'generations.txt'), 'best_time')
    info = dict(map=name,
                record_s=float(record) if record else None,
                record_by=first_value(os.path.join(src, 'wr.txt'), 'player'),
                current_ai_s=float(current) if current else None,
                file=map_file(name))
    with open(os.path.join(dst, 'info.json'), 'w', encoding='utf-8') as f:
        json.dump(info, f, indent=1, ensure_ascii=False)
    note = heights(name, dst) if os.path.exists(os.path.join(src, 'wr.txt')) else 'no heights (no record run)'
    print('%-12s record %s s, current AI %s s, %s' % (name, record, current, note))
    return True


if __name__ == '__main__':
    names = sys.argv[1:] or sorted(os.listdir(TRACKS))
    for n in names:
        prepare(n)
