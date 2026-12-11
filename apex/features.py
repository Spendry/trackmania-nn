"""What the driver sees: the car's own motion, and the road ahead from where it sits.

Nothing here names the map or says how far along it the car is, so what is learned on
one road carries to another."""
import math
import numpy as np
from config import LOOKAHEAD, N_CAR, N_HEIGHT, N_LINE, OBS_DIM

LOOK = np.array(LOOKAHEAD, dtype=np.float64)
LOOK_SCALE = 1.0 / (LOOK + 10.0)
K = len(LOOKAHEAD)

# The left-right mirror image of an observation: these inputs change sign, and the
# left and right wheels swap.
SIGN = np.ones(OBS_DIM, dtype=np.float32)
for _i in (1, 5, 6, 7, 19, 22, 23):
    SIGN[_i] = -1.0
SIGN[N_CAR:N_CAR + N_LINE:2] = -1.0        # the heights that follow are the same in the mirror
PERM = np.arange(OBS_DIM)
PERM[[10, 11, 12, 13, 14, 15, 16, 17]] = [11, 10, 13, 12, 15, 14, 17, 16]


def basis(r, rows):
    """The car's right, up and forward directions from the game's rotation matrix."""
    if rows:
        return (r[0], r[1], r[2]), (r[3], r[4], r[5]), (r[6], r[7], r[8])
    return (r[0], r[3], r[6]), (r[1], r[4], r[7]), (r[2], r[5], r[8])


class AxisVote:
    """Finds which way round the game's rotation matrix is, from the car's own motion:
    a car driving forward moves the way it points."""

    def __init__(self, rows=None):
        self.rows = True if rows is None else rows
        self.decided = rows is not None
        self.n = 0
        self.row_score = 0.0
        self.col_score = 0.0

    def see(self, vx, vz, r):
        if self.decided:
            return False
        hs = math.hypot(vx, vz)
        if hs < 10.0 or abs(r[6] - r[2]) < 0.2:
            return False
        self.row_score += (vx * r[6] + vz * r[8]) / hs
        self.col_score += (vx * r[2] + vz * r[8]) / hs
        self.n += 1
        if self.n >= 12:
            self.rows = self.row_score >= self.col_score
            self.decided = True
            return True
        return False


def observe(line, s, x, y, z, vel, rot, prev_rot, dt, bits, wall, prev_action, rows, heading):
    """The observation at one decision. `heading` is a two-item list remembering the last
    level heading, for the moments the car points straight up or down."""
    right, up, fwd = basis(rot, rows)
    vx, vy, vz = vel
    vf = vx * fwd[0] + vy * fwd[1] + vz * fwd[2]
    vr = vx * right[0] + vy * right[1] + vz * right[2]
    vu = vx * up[0] + vy * up[1] + vz * up[2]
    speed = math.sqrt(vx * vx + vy * vy + vz * vz)
    pitch = yaw = roll = 0.0
    if prev_rot is not None and dt > 0:
        _, pu, pf = basis(prev_rot, rows)
        dfx, dfy, dfz = fwd[0] - pf[0], fwd[1] - pf[1], fwd[2] - pf[2]
        yaw = (dfx * right[0] + dfy * right[1] + dfz * right[2]) / dt
        pitch = (dfx * up[0] + dfy * up[1] + dfz * up[2]) / dt
        dux, duy, duz = up[0] - pu[0], up[1] - pu[1], up[2] - pu[2]
        roll = (dux * right[0] + duy * right[1] + duz * right[2]) / dt
    fx, fz = fwd[0], fwd[2]
    n = math.hypot(fx, fz)
    if n < 0.05:
        fx, fz = heading
    else:
        fx, fz = fx / n, fz / n
        heading[0], heading[1] = fx, fz
    lx, lz = fz, -fx
    if lx * right[0] + lz * right[2] < 0:
        lx, lz = -lx, -lz

    q = np.empty(3 + K)
    q[0], q[1], q[2] = s - 1.0, s, s + 1.0
    q[3:] = s + LOOK
    px, pz = line.at(q)
    tx, tz = px[2] - px[0], pz[2] - pz[0]
    tn = math.hypot(tx, tz) or 1.0
    tx, tz = tx / tn, tz / tn
    ox, oz = px[1] - x, pz[1] - z
    dx = px[3:] - x
    dz = pz[3:] - z

    o = np.empty(OBS_DIM, dtype=np.float32)
    o[0] = vf / 50.0
    o[1] = vr / 20.0
    o[2] = vu / 20.0
    o[3] = speed / 50.0
    o[4] = max(-3.0, min(3.0, pitch / 3.0))
    o[5] = max(-3.0, min(3.0, yaw / 3.0))
    o[6] = max(-3.0, min(3.0, roll / 3.0))
    o[7] = right[1]
    o[8] = up[1]
    o[9] = fwd[1]
    o[10] = 1.0 if bits & 16 else 0.0
    o[11] = 1.0 if bits & 32 else 0.0
    o[12] = 1.0 if bits & 64 else 0.0
    o[13] = 1.0 if bits & 128 else 0.0
    o[14] = 1.0 if bits & 1 else 0.0
    o[15] = 1.0 if bits & 2 else 0.0
    o[16] = 1.0 if bits & 4 else 0.0
    o[17] = 1.0 if bits & 8 else 0.0
    o[18] = 1.0 if wall else 0.0
    o[19] = prev_action[0]
    o[20] = prev_action[1]
    o[21] = prev_action[2]
    o[22] = max(-4.0, min(4.0, (ox * lx + oz * lz) / 10.0))
    o[23] = tx * lx + tz * lz
    o[24] = tx * fx + tz * fz
    o[N_CAR:N_CAR + N_LINE:2] = (dx * lx + dz * lz) * LOOK_SCALE
    o[N_CAR + 1:N_CAR + N_LINE:2] = (dx * fx + dz * fz) * LOOK_SCALE
    # heights: how far the car is above the road here, and how the road rises or falls ahead,
    # both from the car's own height (so a car in the air sees the ground it is coming down to)
    i = N_CAR + N_LINE
    hq = line.height(q[1:])
    if hq is None:
        o[i:i + N_HEIGHT] = 0.0
    else:
        o[i] = max(-4.0, min(4.0, (y - hq[0]) / 5.0))
        o[i + 1:i + N_HEIGHT] = np.clip(4.0 * (hq[2:] - y) * LOOK_SCALE, -4.0, 4.0)
    # pace: how fast the map's record run was going here and at each distance ahead. It is a
    # hint and nothing more: the driver is paid for meters, and is free to be faster.
    i += N_HEIGHT
    vq = line.pace(q[1:])
    if vq is None:
        o[i:] = 0.0
    else:
        o[i] = 1.0
        o[i + 1] = (vq[0] - speed) / 50.0
        o[i + 2:] = vq[2:] / 50.0
    return o
