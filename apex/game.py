"""Talks to one game window through the TrackmaniaNN link plugin (reused as it is).

The plugin sends the car's state every 20 ms of race time and waits for an answer, so
the game never runs ahead of the driver at any game speed. All numbers are little-endian
32-bit. See the plugin's own header for the protocol."""
import socket
import struct
import time

STEP, IDLE = 1, 2
_STEP = struct.Struct('<6i15f')
_INT = struct.Struct('<i')
_DRIVE = struct.Struct('<4i')
_RESTART = _INT.pack(2)
_PASS = _INT.pack(0)


class Game:
    def __init__(self, port, timeout=20.0):
        self.port = port
        self.timeout = timeout
        self.sock = None
        self.f = None

    def connect(self, stop=None):
        self.close()
        while stop is None or not stop.is_set():
            try:
                s = socket.create_connection(('127.0.0.1', self.port), timeout=3)
                s.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                s.settimeout(self.timeout)
                self.sock = s
                self.f = s.makefile('rb', buffering=8192)
                return True
            except OSError:
                time.sleep(2)
        return False

    def close(self):
        for o in (self.f, self.sock):
            try:
                if o is not None:
                    o.close()
            except OSError:
                pass
        self.sock = None
        self.f = None

    def _read(self, n):
        b = self.f.read(n)
        if b is None or len(b) < n:
            raise IOError('the window closed the connection')
        return b

    def read(self):
        """(STEP, 21 numbers) or (IDLE, game state)."""
        kind = _INT.unpack(self._read(4))[0]
        if kind == STEP:
            return STEP, _STEP.unpack(self._read(84))
        if kind == IDLE:
            return IDLE, _INT.unpack(self._read(4))[0]
        raise IOError('unexpected message %d' % kind)

    def read_step(self, stop=None):
        """Waits for the next STEP, through any time the window is out of a race."""
        while True:
            kind, d = self.read()
            if kind == STEP:
                return d
            if stop is not None and stop.is_set():
                raise IOError('stopping')

    def drive(self, steer, gas, brake):
        self.sock.sendall(_DRIVE.pack(1, int(steer * 65536), gas, brake))

    def restart(self):
        self.sock.sendall(_RESTART)

    def let_go(self):
        self.sock.sendall(_PASS)

    def command(self, text):
        b = text.encode('ascii')
        self.sock.sendall(struct.pack('<ii', 10, len(b)) + b)
