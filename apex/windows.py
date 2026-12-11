"""Makes the training windows small and lines them up in the bottom right corner of the screen, so
the show window can have the rest of it, or gives them back the size and place they had. A training window
has its picture off, so a small one loses nothing.

    python windows.py small                 (windows 8501 to 8510)
    python windows.py small 8509            (one window)
    python windows.py restore               (every window made small, back as it was)

A window is found by the port its link plugin listens on: the game process that holds that port.
Where each window was before is kept in windows.json, beside this file, until it is restored.
Nothing is sent to the game: the windows are only moved and sized, and none is brought to front."""
import argparse
import ctypes
import ctypes.wintypes as wt
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
SAVED = os.path.join(HERE, 'windows.json')

user32 = ctypes.windll.user32
try:
    ctypes.windll.shcore.SetProcessDpiAwareness(2)     # sizes in the screen's own pixels
except Exception:
    try:
        user32.SetProcessDPIAware()
    except Exception:
        pass

WNDENUMPROC = ctypes.WINFUNCTYPE(wt.BOOL, wt.HWND, wt.LPARAM)
user32.EnumWindows.argtypes = (WNDENUMPROC, wt.LPARAM)
user32.GetWindowThreadProcessId.argtypes = (wt.HWND, ctypes.POINTER(wt.DWORD))
user32.IsWindowVisible.argtypes = (wt.HWND,)
user32.GetWindow.argtypes = (wt.HWND, wt.UINT)
user32.GetWindow.restype = wt.HWND
user32.GetWindowRect.argtypes = (wt.HWND, ctypes.POINTER(wt.RECT))
user32.SetWindowPos.argtypes = (wt.HWND, wt.HWND, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int, wt.UINT)
user32.IsZoomed.argtypes = (wt.HWND,)
user32.IsIconic.argtypes = (wt.HWND,)
user32.ShowWindow.argtypes = (wt.HWND, ctypes.c_int)
user32.SystemParametersInfoW.argtypes = (wt.UINT, wt.UINT, ctypes.c_void_p, wt.UINT)

SWP_NOZORDER, SWP_NOACTIVATE = 0x0004, 0x0010
SW_SHOWNOACTIVATE = 4
GW_OWNER = 4
SPI_GETWORKAREA = 0x0030


def ports_arg(text):
    ports = []
    for part in text.split(','):
        if '-' in part:
            a, b = part.split('-')
            ports.extend(range(int(a), int(b) + 1))
        elif part:
            ports.append(int(part))
    return ports


def game_pids():
    """The game's process for each port a link plugin listens on."""
    out = subprocess.run(['netstat', '-ano', '-p', 'TCP'], capture_output=True, text=True).stdout
    games = subprocess.run(['tasklist', '/fi', 'imagename eq TmForever.exe', '/fo', 'csv', '/nh'],
                           capture_output=True, text=True).stdout
    game = {int(row.split('","')[1]) for row in games.splitlines() if row.count('","') >= 2}
    found = {}
    for row in out.splitlines():
        parts = row.split()
        if len(parts) >= 5 and parts[0] == 'TCP' and parts[3] == 'LISTENING':
            try:
                port, pid = int(parts[1].rsplit(':', 1)[1]), int(parts[4])
            except ValueError:
                continue
            if pid in game:
                found[port] = pid
    return found


def main_window(pid):
    """The process's biggest visible top-level window."""
    found = []

    def each(hwnd, _):
        owner = wt.DWORD()
        user32.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid and user32.IsWindowVisible(hwnd) and not user32.GetWindow(hwnd, GW_OWNER):
            r = wt.RECT()
            user32.GetWindowRect(hwnd, ctypes.byref(r))
            found.append(((r.right - r.left) * (r.bottom - r.top), hwnd))
        return True

    user32.EnumWindows(WNDENUMPROC(each), 0)
    return max(found)[1] if found else None


def rect_of(hwnd):
    r = wt.RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(r))
    return [r.left, r.top, r.right - r.left, r.bottom - r.top]


def place(hwnd, x, y, w, h):
    if user32.IsZoomed(hwnd) or user32.IsIconic(hwnd):
        user32.ShowWindow(hwnd, SW_SHOWNOACTIVATE)
    return bool(user32.SetWindowPos(hwnd, None, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE))


def load_saved():
    try:
        with open(SAVED) as f:
            return {int(k): v for k, v in json.load(f).items()}
    except (OSError, ValueError):
        return {}


def store(saved):
    if saved:
        with open(SAVED, 'w') as f:
            json.dump({str(k): v for k, v in sorted(saved.items())}, f, indent=1)
    elif os.path.exists(SAVED):
        os.remove(SAVED)


def small(ports, width, slots=None):
    """Lines the windows up in the bottom right corner of the main screen, five to a row."""
    pids = game_pids()
    area = wt.RECT()
    user32.SystemParametersInfoW(SPI_GETWORKAREA, 0, ctypes.byref(area), 0)
    cols = 5
    w = min(width, (area.right - area.left) // cols)
    h = w * 3 // 4
    saved = load_saved()
    done = 0
    for i, port in enumerate(ports):
        hwnd = main_window(pids[port]) if port in pids else None
        if hwnd is None:
            print('window %d: not found' % port)
            continue
        slot = slots[i] if slots else i
        x = area.right - (cols - slot % cols) * w
        y = area.bottom - (slot // cols + 1) * h
        if port not in saved:                # where it was before it was first made small
            saved[port] = rect_of(hwnd)
        ok = place(hwnd, x, y, w, h)
        print('window %d: %s' % (port, 'made small' if ok else 'could not be moved'))
        done += ok
    store(saved)
    return done


def restore(ports=None):
    pids = game_pids()
    saved = load_saved()
    for port in sorted(saved):
        if ports and port not in ports:
            continue
        hwnd = main_window(pids[port]) if port in pids else None
        if hwnd is None:
            print('window %d: not open, forgotten' % port)
        else:
            x, y, w, h = saved[port]
            print('window %d: %s' % (port, 'back as it was' if place(hwnd, x, y, w, h) else 'could not be moved'))
        del saved[port]
    store(saved)


def main():
    ap = argparse.ArgumentParser(description='Makes the training windows small, or gives them back their size.')
    ap.add_argument('what', choices=('small', 'restore'))
    ap.add_argument('ports', nargs='?', default=None, help='which windows, as 8501-8510 or 8503,8509 (8501 to 8510 unless you say)')
    ap.add_argument('--width', type=int, default=384, help='the width of a small window in pixels (4:3)')
    args = ap.parse_args()
    if args.what == 'small':
        ports = ports_arg(args.ports or '8501-8510')
        slots = [p - 8501 for p in ports] if all(8501 <= p <= 8510 for p in ports) else None
        small(ports, args.width, slots)
    else:
        restore(ports_arg(args.ports) if args.ports else None)
    return 0


if __name__ == '__main__':
    sys.exit(main())
