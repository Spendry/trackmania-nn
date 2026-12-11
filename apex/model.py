"""The network: an implicit quantile network (IQN) with a dueling head.

For a state and a quantile level tau it gives, for every action, that quantile of the
discounted progress the car will make from here. Averaging over tau gives the action's
value; training on the whole distribution is steadier than training on the average."""
import math
import torch
import torch.nn as nn
import torch.nn.functional as F


class IQN(nn.Module):
    def __init__(self, obs_dim, n_actions, hidden=512, embed=64):
        super().__init__()
        self.trunk = nn.Sequential(
            nn.Linear(obs_dim, hidden), nn.LeakyReLU(0.01),
            nn.Linear(hidden, hidden), nn.LeakyReLU(0.01))
        self.tau_fc = nn.Linear(embed, hidden)
        self.adv = nn.Sequential(nn.Linear(hidden, hidden // 2), nn.LeakyReLU(0.01), nn.Linear(hidden // 2, n_actions))
        self.val = nn.Sequential(nn.Linear(hidden, hidden // 2), nn.LeakyReLU(0.01), nn.Linear(hidden // 2, 1))
        self.register_buffer('freq', math.pi * torch.arange(1, embed + 1, dtype=torch.float32))

    def forward(self, obs, tau):
        """obs (B, D), tau (B, N) -> quantile values (B, N, actions)."""
        x = self.trunk(obs)
        phi = F.relu(self.tau_fc(torch.cos(tau.unsqueeze(-1) * self.freq)))
        h = x.unsqueeze(1) * phi
        adv = self.adv(h)
        return self.val(h) + adv - adv.mean(-1, keepdim=True)

    def q_values(self, obs, tau):
        return self.forward(obs, tau).mean(1)


def act_taus(k):
    """Evenly spaced quantile levels, so a car's choice is the same every time."""
    return ((torch.arange(k, dtype=torch.float32) + 0.5) / k).unsqueeze(0)


def fit_inputs(state, obs_dim):
    """A network saved when the driver had fewer inputs: the new inputs start with zero weights,
    so it drives exactly as it did until it learns to use them."""
    w = state['trunk.0.weight']
    if w.shape[1] < obs_dim:
        state = dict(state)
        state['trunk.0.weight'] = torch.cat([w, w.new_zeros(w.shape[0], obs_dim - w.shape[1])], dim=1)
    return state
