"""The learner: keeps what every car has seen, and trains the network on it."""
import collections
import copy
import csv
import json
import os
import queue
import time

import numpy as np
import torch
import torch.nn.functional as F

from config import MIRROR_ACTION, N_ACTIONS, OBS_DIM
from features import PERM, SIGN
from model import IQN, fit_inputs

EP_FIELDS = ('wall_s', 'car', 'map', 'eps', 'paced', 'explore_from', 'version', 'steps', 'race_time', 'progress', 'reason',
             'finish_time', 'wall_hits', 'top_kmh', 'decisions_per_s')
TRAIN_FIELDS = ('wall_s', 'updates', 'transitions', 'episodes', 'replay', 'loss', 'q_mean',
                'transitions_per_s', 'updates_per_s', 'finishes', 'by_map')


HEAD_OUT = ('adv.2.weight', 'adv.2.bias', 'val.2.weight', 'val.2.bias')    # the last layer of both heads


class Replay:
    """The last few million decisions, kept on the graphics card."""

    def __init__(self, cap, dev):
        self.cap, self.dev = cap, dev
        self.obs = torch.empty((cap, OBS_DIM), dtype=torch.float32, device=dev)
        self.nxt = torch.empty((cap, OBS_DIM), dtype=torch.float32, device=dev)
        self.act = torch.empty(cap, dtype=torch.long, device=dev)
        self.rew = torch.empty(cap, dtype=torch.float32, device=dev)
        self.disc = torch.empty(cap, dtype=torch.float32, device=dev)
        self.size = self.pos = 0

    def add(self, obs, act, rew, nxt, disc):
        n = len(act)
        if n > self.cap:
            obs, act, rew, nxt, disc = obs[-self.cap:], act[-self.cap:], rew[-self.cap:], nxt[-self.cap:], disc[-self.cap:]
            n = self.cap
        idx = (self.pos + torch.arange(n, device=self.dev)) % self.cap
        self.obs[idx] = torch.from_numpy(obs).to(self.dev)
        self.nxt[idx] = torch.from_numpy(nxt).to(self.dev)
        self.act[idx] = torch.from_numpy(act).to(self.dev)
        self.rew[idx] = torch.from_numpy(rew).to(self.dev)
        self.disc[idx] = torch.from_numpy(disc).to(self.dev)
        self.pos = (self.pos + n) % self.cap
        self.size = min(self.size + n, self.cap)

    def sample(self, n):
        i = torch.randint(0, self.size, (n,), device=self.dev)
        return self.obs[i], self.act[i], self.rew[i], self.nxt[i], self.disc[i]


def loss_reference(hist, held=None):
    """What the loss is judged against: its middle value over the last twenty minutes, once the first
    ten of them were steady. None while there is nothing steady to judge by (a new run, new inputs)."""
    if held is not None:
        return held
    if len(hist) < 40:
        return None
    old = list(hist)[:-4]
    first = old[:20]
    if min(first) <= 0 or max(first) >= 1.5 * min(first):
        return None
    return float(np.median(old))


class Learner:
    def __init__(self, cfg, run_dir, w_qs, lengths, caps, init=None, resume=None):
        self.cfg, self.run_dir, self.w_qs = cfg, run_dir, w_qs
        self.lengths = lengths                      # each map's line length, by name
        self.dev = torch.device('cuda' if torch.cuda.is_available() else 'cpu')
        self.net = IQN(OBS_DIM, N_ACTIONS, cfg.hidden, cfg.tau_embed).to(self.dev)
        self.tgt = IQN(OBS_DIM, N_ACTIONS, cfg.hidden, cfg.tau_embed).to(self.dev)
        self.tgt.load_state_dict(self.net.state_dict())
        self.opt = torch.optim.Adam(self.net.parameters(), lr=cfg.lr, eps=1e-5)
        self.caps = caps                            # how many decisions to keep for each map
        self.replays = {}                           # a memory for each map, made when its first run comes in
        self.sign = torch.from_numpy(SIGN).to(self.dev)
        self.perm = torch.from_numpy(PERM).to(self.dev)
        self.mirror_action = torch.tensor(MIRROR_ACTION, device=self.dev)
        self.updates = self.transitions = self.episodes = self.version = self.finishes = 0
        self.session_transitions = self.session_updates = 0
        self.best_drive = {m: float('inf') for m in lengths}    # the best-driving cars' best finish
        self.best_any = {m: float('inf') for m in lengths}      # any car's
        self.loss_ema = self.q_ema = 0.0
        self.published = collections.OrderedDict()
        self.drive_progress = {m: collections.deque(maxlen=20) for m in lengths}
        self.start = self.last_log = self.last_ckpt = time.time()
        self.last_flush = self.start
        self.best_trace, self.last_trace = {}, {}
        # no value may be more than the road a car could cover at top speed, held for ever
        self.value_cap = cfg.top_speed * cfg.skip * cfg.step_ms / 1000.0 * cfg.reward_per_m / (1.0 - cfg.gamma)
        self.loss_hist = collections.deque(maxlen=40)   # the loss at each log line: twenty minutes of it
        self.loss_ref = None                            # what the loss was before a step back, until the history fills again
        self.good = None                                # the weights at the last checkpoint taken while the loss was steady
        self.good_at = self.back_at = 0.0
        self.steady_loss = True
        self.backs = 0
        self.saved_as = 'checkpoint.pt'
        self.loss_map, self.shares_now = {}, {}
        self.last_publish = 0.0
        self.log_transitions = self.log_updates = 0
        self.publish_first = False
        if resume or init:
            ck = torch.load(resume or init, map_location=self.dev)
            # A network that learned with another reward scale is brought to this one: its values
            # are a straight multiple, so scaling the last layer of both heads converts it exactly.
            was = ck.get('reward_per_m') or ck.get('config', {}).get('reward_per_m') or 0.1
            scale = cfg.reward_per_m / was
            for part in ('net', 'tgt'):
                if part in ck and abs(scale - 1.0) > 1e-9:
                    for k in HEAD_OUT:
                        ck[part][k] = ck[part][k] * scale
            self.net.load_state_dict(fit_inputs(ck['net'], OBS_DIM))
            self.tgt.load_state_dict(fit_inputs(ck.get('tgt', ck['net']), OBS_DIM))
            self.publish_first = True
            if resume:
                try:
                    self.opt.load_state_dict(ck['opt'])
                except (ValueError, RuntimeError):
                    pass                              # saved for a network of another size
                for k in ('updates', 'transitions', 'episodes', 'version', 'finishes'):
                    setattr(self, k, ck.get(k, getattr(self, k)))
                for k in ('best_drive', 'best_any'):
                    old = ck.get(k)
                    if isinstance(old, dict):
                        getattr(self, k).update({m: v for m, v in old.items() if m in lengths})
                    elif old is not None and len(lengths) == 1:
                        getattr(self, k)[next(iter(lengths))] = old
        # The steady network: a running average of the weights. The learning network shifts a little
        # with every update, and a lap driven with it is a second or two faster or slower from one
        # minute to the next; the average is what the best-driving cars use.
        self.steady = {k: v.detach().clone() for k, v in self.net.state_dict().items()}
        if (resume or init) and 'steady' in ck:
            for k, v in fit_inputs(ck['steady'], OBS_DIM).items():
                self.steady[k].copy_(v.to(self.dev) * (scale if k in HEAD_OUT else 1.0))
        if resume or init:
            self.keep_good()                          # a network that was saved is one worth going back to
        self.ep_file, self.ep_csv = self._csv('episodes.csv', EP_FIELDS)
        self.tr_file, self.tr_csv = self._csv('train.csv', TRAIN_FIELDS)

    def _csv(self, name, fields):
        path = os.path.join(self.run_dir, name)
        new = not os.path.exists(path)
        f = open(path, 'a', newline='')
        w = csv.DictWriter(f, fieldnames=fields, extrasaction='ignore')
        if new:
            w.writeheader()
        return f, w

    # -- data in ------------------------------------------------------------------
    def drain(self, out_q):
        n = 0
        while n < 64:
            try:
                msg = out_q.get_nowait()
            except queue.Empty:
                break
            n += 1
            _, st, obs, act, rew, nxt, disc = msg
            m = st['map']
            if m not in self.replays:
                self.replays[m] = Replay(self.caps[m], self.dev)
            self.replays[m].add(obs, act, rew, nxt, disc)
            self.transitions += len(act)
            self.session_transitions += len(act)
            self.episodes += 1
            self.record(st)
        return n

    def say(self, text):
        """Prints a line, and adds it to the run's train.log for the dashboard."""
        print(text, flush=True)
        try:
            with open(os.path.join(self.run_dir, 'train.log'), 'a', encoding='utf-8') as f:
                f.write('%s %s\n' % (time.strftime('%H:%M:%S'), text.strip()))
        except OSError:
            pass

    def _json(self, obj, name):
        path = os.path.join(self.run_dir, name)
        try:
            with open(path + '.tmp', 'w') as f:
                json.dump(obj, f, separators=(',', ':'))
            os.replace(path + '.tmp', path)
        except OSError:
            pass                                  # the folder's sync may hold the file; the next drive writes it again

    def keep_trace(self, st, trace):
        """Keeps a best-effort drive's time and speed along the road, for the dashboard: the latest
        drive on each map, and the best one (the fastest finish, or the furthest drive while there is none)."""
        m = st['map']
        doc = dict(map=m, wall_s=st['wall_s'], car=st['car'], progress=st['progress'], reason=st['reason'],
                   finish_time=st['finish_time'], race_time=st['race_time'], m=trace['m'], t=trace['t'], kmh=trace['kmh'])
        now = time.time()
        if now - self.last_trace.get(m, 0.0) > 5.0:
            self.last_trace[m] = now
            self._json(doc, 'last %s.trace.json' % m)
        if m not in self.best_trace:              # a run carried on: what its best drive was before
            old = None
            try:
                with open(os.path.join(self.run_dir, 'best %s.trace.json' % m)) as f:
                    old = json.load(f)
            except (OSError, ValueError):
                pass
            self.best_trace[m] = (2, 0.0) if not old else (
                (0, old['finish_time']) if old.get('reason') == 'finish' and old.get('finish_time') else (1, -float(old.get('progress') or 0.0)))
        key = (0, st['finish_time']) if st['reason'] == 'finish' else (1, -st['progress'])
        if key < self.best_trace[m]:
            self.best_trace[m] = key
            # with the controls it was driven with and their race times, which the show window plays back
            self._json(dict(doc, a=trace.get('a'), at=trace.get('at')), 'best %s.trace.json' % m)

    def record(self, st):
        trace = st.pop('trace', None)
        st['wall_s'] = round(time.time() - self.start, 1)
        self.ep_csv.writerow(st)
        if time.time() - self.last_flush > 2.0:    # the dashboard reads this file as it grows
            self.ep_file.flush()
            self.last_flush = time.time()
        m = st['map']
        driving = st['eps'] == 0
        if driving:
            self.drive_progress[m].append(st['progress'])
            if trace:
                self.keep_trace(st, trace)
        if st['reason'] != 'finish':
            return
        self.finishes += 1
        ft = st['finish_time']
        if ft < self.best_any[m]:
            self.best_any[m] = ft
        if driving and ft < self.best_drive[m]:
            self.best_drive[m] = ft
            state = self.published.get(st['version'])     # the weights that run was driven with
            if state is None:
                state = self._state(self.steady)
            best = dict(net={k: torch.from_numpy(v) for k, v in state.items()}, time=ft, map=m,
                        reward_per_m=self.cfg.reward_per_m,
                        version=st['version'], updates=self.updates, transitions=self.transitions)
            self._save(best, 'best %s.pt' % m)
            if len(self.lengths) == 1:
                self._save(best, 'best.pt')
            self.say('*** %s: new best drive %.2f s (%.1f min in, %.1f h of driving)' % (
                m, ft, (time.time() - self.start) / 60, self.transitions * self.cfg.skip * self.cfg.step_ms / 3.6e6))

    # -- learning ------------------------------------------------------------------
    @property
    def replay_size(self):
        return sum(r.size for r in self.replays.values())

    def shares(self, n):
        """How many of a batch of n come from each map: in proportion to the square root of what
        is kept for it, so a map with little driving still gets a real share of the learning."""
        ready = [m for m, r in self.replays.items() if r.size >= 2000] or list(self.replays)
        w = np.sqrt([self.replays[m].size for m in ready])
        k = np.maximum((w / w.sum() * n).astype(int), 1)
        k[int(np.argmax(k))] += n - int(k.sum())
        return dict(zip(ready, (int(v) for v in k)))

    def sample(self, n):
        sh = self.shares(n)
        self.shares_now = sh
        if len(sh) == 1:
            return self.replays[next(iter(sh))].sample(n)
        parts = [self.replays[m].sample(k) for m, k in sh.items()]
        return tuple(torch.cat(x) for x in zip(*parts))

    def update(self):
        cfg = self.cfg
        obs, act, rew, nxt, disc = self.sample(cfg.batch)
        B, N = cfg.batch, cfg.n_tau
        if cfg.mirror:
            m = torch.rand(B, device=self.dev) < 0.5
            mm = m.unsqueeze(1)
            obs = torch.where(mm, (obs * self.sign)[:, self.perm], obs)
            nxt = torch.where(mm, (nxt * self.sign)[:, self.perm], nxt)
            act = torch.where(m, self.mirror_action[act], act)
        tau = torch.rand(B, N, device=self.dev)
        q = self.net(obs, tau).gather(2, act.view(B, 1, 1).expand(B, N, 1)).squeeze(2)      # B, N
        with torch.no_grad():
            best = self.net.q_values(nxt, torch.rand(B, N, device=self.dev)).argmax(1)
            qn = self.tgt(nxt, torch.rand(B, N, device=self.dev))
            qn = qn.gather(2, best.view(B, 1, 1).expand(B, N, 1)).squeeze(2)                 # B, N
            qn.clamp_(max=self.value_cap)
            target = rew.unsqueeze(1) + disc.unsqueeze(1) * qn
        td = target.unsqueeze(1) - q.unsqueeze(2)                                             # B, N, N
        huber = F.smooth_l1_loss(q.unsqueeze(2).expand_as(td), target.unsqueeze(1).expand_as(td), reduction='none')
        weight = (tau.unsqueeze(2) - (td.detach() < 0).float()).abs()
        per = (weight * huber).sum(1).mean(1)                                                 # each row's loss
        loss = per.mean()
        self.opt.zero_grad(set_to_none=True)
        loss.backward()
        torch.nn.utils.clip_grad_norm_(self.net.parameters(), cfg.grad_clip)
        self.opt.step()
        with torch.no_grad():
            for k, v in self.net.named_parameters():
                self.steady[k].lerp_(v, 1.0 - cfg.steady_keep)
        self.updates += 1
        self.session_updates += 1
        if self.updates % cfg.target_every == 0:
            self.tgt.load_state_dict(self.net.state_dict())
        if self.updates % 50 == 0:
            a = 0.05
            self.loss_ema += a * (loss.item() - self.loss_ema)
            self.q_ema += a * (q.mean().item() - self.q_ema)
            i = 0
            for m, k in self.shares_now.items():      # and each map's own loss: its rows are together in the batch
                v = per[i:i + k].mean().item()
                i += k
                self.loss_map[m] = self.loss_map.get(m, v) + a * (v - self.loss_map.get(m, v))

    # -- weights out -----------------------------------------------------------------
    def _state(self, weights=None):
        return {k: v.detach().cpu().numpy() for k, v in (weights or self.net.state_dict()).items()}

    def publish(self):
        self.version += 1
        state = self._state()
        steady = self._state(self.steady)
        self.published[self.version] = steady
        # a map counts as one the driver can finish when its last 20 best-effort drives average 90% of it
        solved = tuple(m for m, d in self.drive_progress.items() if len(d) >= 5 and np.mean(d) >= 0.9 * self.lengths[m])
        reach = {m: float(np.median(d)) for m, d in self.drive_progress.items() if len(d) >= 3}
        while len(self.published) > 40:
            self.published.popitem(last=False)
        for q in self.w_qs:
            try:
                q.put_nowait(dict(version=self.version, state=state, steady=steady, solved=solved, reach=reach))
            except queue.Full:
                try:
                    q.get_nowait()
                except queue.Empty:
                    pass
                try:
                    q.put_nowait(dict(version=self.version, state=state, steady=steady, solved=solved, reach=reach))
                except queue.Full:
                    pass
        self.last_publish = time.time()

    def _save(self, obj, name):
        path = os.path.join(self.run_dir, name)
        tmp = path + '.tmp'
        for attempt in range(5):
            try:
                torch.save(obj, tmp)
                os.replace(tmp, path)
                return True
            except OSError:
                time.sleep(0.5)        # the folder's sync may hold the file for a moment
        print('could not write %s' % path, flush=True)
        return False

    def keep_good(self):
        """Remembers the weights as they are now, to go back to if the loss runs away."""
        self.good = dict(net={k: v.detach().clone() for k, v in self.net.state_dict().items()},
                         tgt={k: v.detach().clone() for k, v in self.tgt.state_dict().items()},
                         opt=copy.deepcopy(self.opt.state_dict()),
                         steady={k: v.detach().clone() for k, v in self.steady.items()})
        self.good_at = time.time()

    def watch_loss(self):
        """A guard against the values running away. In run general-v9 the loss sat near 0.07 for half an
        hour, then went to 1.6 in fifteen minutes while the driving on Long Test fell apart: the network
        had come to value the approach to its first hill at 1,340 m of road ahead, three times what is
        there. So: once the loss has been steady, a loss of twice that sends the learner back to the
        weights of its last steady checkpoint, and no checkpoint is saved over a steady one meanwhile."""
        h = self.loss_hist
        h.append(self.loss_ema)
        if self.loss_ref is not None and len(h) >= 40:
            self.loss_ref = None                      # twenty minutes on: judge by the history again
        ref = loss_reference(h, self.loss_ref)
        if not ref:
            self.steady_loss = True
            return
        ratio = self.loss_ema / ref
        self.steady_loss = ratio < 1.5
        if ratio > 2.0 and self.good is not None and time.time() - self.back_at > 600:
            g, was = self.good, self.loss_ema
            self.net.load_state_dict(g['net'])
            self.tgt.load_state_dict(g['tgt'])
            try:
                self.opt.load_state_dict(copy.deepcopy(g['opt']))
            except (ValueError, RuntimeError):
                pass
            for k, v in g['steady'].items():
                self.steady[k].copy_(v)
            self.backs += 1
            self.back_at = time.time()
            self.loss_ref, self.loss_ema, self.steady_loss = ref, ref, True
            h.clear()
            self.say('*** the loss ran from %.3f to %.3f: back to the network of %.0f min ago (time %d this run)' % (
                ref, was, (self.back_at - self.good_at) / 60, self.backs))
            self.publish()

    def checkpoint(self, name='checkpoint.pt'):
        if name == 'checkpoint.pt':
            if self.steady_loss:
                self.keep_good()
            else:
                name = 'unsteady.pt'                  # the last steady checkpoint stays as it is
        self.saved_as = name
        self._save(dict(net=self.net.state_dict(), tgt=self.tgt.state_dict(), opt=self.opt.state_dict(),
                        steady=self.steady,
                        reward_per_m=self.cfg.reward_per_m,
                        updates=self.updates, transitions=self.transitions, episodes=self.episodes,
                        version=self.version, finishes=self.finishes, best_drive=self.best_drive,
                        best_any=self.best_any, config=self.cfg.to_dict()), name)
        self.last_ckpt = time.time()

    # -- reporting -----------------------------------------------------------------
    def log(self):
        self.watch_loss()
        now = time.time()
        span = max(now - self.last_log, 1e-6)
        tps = (self.session_transitions - self.log_transitions) / span
        ups = (self.session_updates - self.log_updates) / span
        self.log_transitions, self.log_updates, self.last_log = self.session_transitions, self.session_updates, now
        by_map, parts = {}, []
        sh = self.shares(self.cfg.batch) if self.replays else {}
        for m, length in self.lengths.items():
            dp = float(np.mean(self.drive_progress[m])) / length if self.drive_progress[m] else 0.0
            bd, ba = self.best_drive[m], self.best_any[m]
            by_map[m] = dict(best_drive=bd if bd < 1e9 else None, best_any=ba if ba < 1e9 else None, drive_progress=round(dp, 3),
                             kept=self.replays[m].size if m in self.replays else 0, batch_share=sh.get(m, 0),
                             loss=round(self.loss_map.get(m, 0.0), 4))
            if m not in self.replays:
                continue
            parts.append('%s: %s, last 20 drives reach %.0f%%' % (m, '%.2f s' % bd if bd < 1e9 else 'no finish yet', dp * 100))
        row = dict(wall_s=round(now - self.start, 1), updates=self.updates, transitions=self.transitions,
                   episodes=self.episodes, replay=self.replay_size, loss=round(self.loss_ema, 4),
                   q_mean=round(self.q_ema, 2), transitions_per_s=round(tps, 1), updates_per_s=round(ups, 1),
                   finishes=self.finishes, by_map=json.dumps(by_map))
        self.tr_csv.writerow(row)
        self.tr_file.flush()
        self.ep_file.flush()
        print('%6.1f min | %8d decisions (%5.0f/s, %.1f h driven) | %7d updates (%4.0f/s) | runs %6d, finishes %5d | %s | loss %.3f q %.1f' % (
                  (now - self.start) / 60, self.transitions, tps,
                  self.transitions * self.cfg.skip * self.cfg.step_ms / 3.6e6, self.updates, ups,
                  self.episodes, self.finishes, ' | '.join(parts), self.loss_ema, self.q_ema), flush=True)

    def loop(self, out_q, stop):
        cfg = self.cfg
        if self.publish_first:
            self.publish()
        while not stop.is_set():
            got = self.drain(out_q)
            if self.replay_size >= cfg.warmup:
                budget = (self.session_transitions - cfg.warmup) * cfg.reuse / cfg.batch - self.session_updates
                n = int(min(budget, 16))
                for _ in range(n):
                    self.update()
                if n <= 0 and not got:
                    time.sleep(0.004)
            elif not got:
                time.sleep(0.05)
            now = time.time()
            if self.session_updates > 0 and now - self.last_publish > cfg.publish_s:
                self.publish()
            if now - self.last_log > cfg.log_s:
                self.log()
            if now - self.last_ckpt > cfg.checkpoint_s:
                self.checkpoint()
