"""The reference line of a map: a path from start to finish, a point every 2 m.

The driver is never asked to follow it. It is the ruler that progress is measured
along, and what the driver sees of the road ahead."""
import os

import numpy as np


class Line:
    def __init__(self, path):
        pts, cps = [], []
        with open(path) as f:
            for row in f:
                p = row.split()
                if not p:
                    continue
                if p[0] == 'cp':
                    cps.append(float(p[1]))
                elif p[0][0] in '-.0123456789':
                    pts.append((float(p[0]), float(p[1])))
        xz = np.array(pts, dtype=np.float64)
        keep = np.concatenate([[True], np.hypot(*np.diff(xz, axis=0).T) > 1e-6])
        self.xz = xz[keep]
        seg = np.diff(self.xz, axis=0)
        self.seg_len = np.hypot(seg[:, 0], seg[:, 1])
        self.s = np.concatenate([[0.0], np.cumsum(self.seg_len)])
        self.length = float(self.s[-1])
        self.checkpoints = cps
        # the same line, run on straight 60 m before the start and 400 m past the finish,
        # so the road ahead has a value everywhere
        t0 = seg[0] / self.seg_len[0]
        t1 = seg[-1] / self.seg_len[-1]
        before = np.arange(-60.0, 0.0, 2.0)
        after = np.arange(2.0, 402.0, 2.0)
        self.es = np.concatenate([before, self.s, self.length + after])
        self.ex = np.concatenate([self.xz[0, 0] + before * t0[0], self.xz[:, 0], self.xz[-1, 0] + after * t1[0]])
        self.ez = np.concatenate([self.xz[0, 1] + before * t0[1], self.xz[:, 1], self.xz[-1, 1] + after * t1[1]])
        # the road's height at each point of the line, where the map has been measured (height.txt
        # beside the line, a row for each point); level before the start and past the finish
        self.h = None
        hp = os.path.join(os.path.dirname(path), 'height.txt')
        if os.path.exists(hp):
            h = np.loadtxt(hp, dtype=np.float64, ndmin=1)
            if len(h) == len(self.xz):
                self.h = h
                self.eh = np.concatenate([np.full(len(before), h[0]), h, np.full(len(after), h[-1])])
        # the speed the record run had at each point (pace.txt), where the map has a record run
        self.v = None
        vp = os.path.join(os.path.dirname(path), 'pace.txt')
        if os.path.exists(vp):
            v = np.loadtxt(vp, dtype=np.float64, ndmin=1)
            if len(v) == len(self.xz):
                self.v = v
                self.ev = np.concatenate([np.full(len(before), v[0]), v, np.full(len(after), v[-1])])

    def at(self, s):
        """The line's x and z at each distance in s."""
        return np.interp(s, self.es, self.ex), np.interp(s, self.es, self.ez)

    def height(self, s):
        """The road's height at each distance in s (None when the map has no heights)."""
        if self.h is None:
            return None
        return np.interp(s, self.es, self.eh)

    def pace(self, s):
        """The record run's speed, in m/s, at each distance in s (None when the map has none)."""
        if self.v is None:
            return None
        return np.interp(s, self.es, self.ev)

    def project(self, x, z, hint, back=20.0, ahead=80.0):
        """The distance along the line nearest to (x, z), looking only from `back` behind
        the last known distance to `ahead` past it, and how far from the line that is."""
        i0 = max(int(np.searchsorted(self.s, hint - back)) - 1, 0)
        i1 = min(int(np.searchsorted(self.s, hint + ahead)) + 1, len(self.s))
        if i1 - i0 < 2:
            i0 = max(i1 - 2, 0)
        a = self.xz[i0:i1 - 1]
        ab = self.xz[i0 + 1:i1] - a
        ln = self.seg_len[i0:i1 - 1]
        apx = x - a[:, 0]
        apz = z - a[:, 1]
        t = np.clip((apx * ab[:, 0] + apz * ab[:, 1]) / (ln * ln), 0.0, 1.0)
        dx = apx - t * ab[:, 0]
        dz = apz - t * ab[:, 1]
        d2 = dx * dx + dz * dz
        k = int(np.argmin(d2))
        return float(self.s[i0 + k] + t[k] * ln[k]), float(np.sqrt(d2[k]))
