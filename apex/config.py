"""Every setting of the Apex driver, in one place."""
from dataclasses import dataclass, asdict

# The actions: five steering positions with each of four pedal states.
STEER = (-1.0, -0.5, 0.0, 0.5, 1.0)
PEDALS = ((1, 0), (0, 0), (0, 1), (1, 1))          # gas, coast, brake, gas and brake
ACTIONS = tuple((s, g, b) for (g, b) in PEDALS for s in STEER)   # index = pedal * 5 + steer
N_ACTIONS = len(ACTIONS)
TRACE_M = 20.0     # a best-effort drive's time and speed are noted every this many meters, for the dashboard
MIRROR_ACTION = tuple(p * 5 + (4 - s) for p in range(4) for s in range(5))
GAS_STRAIGHT = 2
RANDOM_PEDAL_P = (0.62, 0.14, 0.10, 0.14)           # exploring cars mostly keep the gas down

# The road ahead: the reference line this many meters further on, seen from the car.
LOOKAHEAD = (2, 5, 8, 12, 16, 21, 27, 34, 42, 51, 61, 72, 84, 97, 111, 126,
             142, 159, 177, 196, 216, 237, 259, 282)
N_CAR = 25                                          # inputs about the car itself
N_LINE = 2 * len(LOOKAHEAD)                         # where the line is at each distance ahead
N_HEIGHT = 1 + len(LOOKAHEAD)                       # how high the car is over the road, and the road's height ahead
N_PACE = 2 + len(LOOKAHEAD)                         # the record run's speed here and ahead, where the map has one
OBS_DIM = N_CAR + N_LINE + N_HEIGHT + N_PACE


@dataclass
class Config:
    # the game
    ports: tuple = tuple(range(8500, 8510))
    speed: float = 10.0          # game speed in the training windows
    step_ms: int = 20            # the link plugin sends the car's state this often (race time)
    skip: int = 2                # plugin steps for each decision: 40 ms
    # how the cars on one map explore: the chance of a random action, for the first, second, third car...
    # (the first drives its best; the spread runs from nearly the best to a lot of trying)
    epsilons: tuple = (0.0, 0.01, 0.04, 0.1, 0.002, 0.02, 0.07, 0.005, 0.03, 0.015)
    long_hold_p: float = 0.25    # the share of random actions that are held for 0.3 to 1.6 s
    # On a map the driver cannot finish yet, this share of the exploring runs are paced: the car
    # steers itself but lifts or brakes wherever it is going faster than the record run did, times
    # a factor drawn for the run. It shows the driver, early, what slowing where the record slowed is worth.
    paced_p: float = 0.6
    paced_factor: tuple = (0.8, 1.25)
    paced_back_m: float = 900.0  # a paced run drives as well as it can to a point this far, at most, short of
    paced_short_m: float = 250.0 # where the best-effort drives end (and this far at least), and is paced from there
    # Exploring runs with long holds end within seconds, which left most of their driving on the first
    # kilometre of a map. So this share of them drive as well as they can to a point picked evenly
    # along the road the driver can already reach, and explore from there.
    explore_from_p: float = 0.8
    # when a run ends early
    off_line_m: float = 40.0     # this far from the line
    stall_s: float = 2.5         # this long without gaining stall_gain_m
    stall_gain_m: float = 3.0
    slow_after_s: float = 12.0   # after this long, an average under slow_speed m/s ends the run
    slow_speed: float = 10.0
    # learning
    gamma: float = 0.995         # per decision: a horizon of about 8 s
    n_step: int = 4
    reward_per_m: float = 0.01      # a value of 1 is 100 m of road
    hidden: int = 512
    tau_embed: int = 64
    n_tau: int = 16              # quantiles drawn per state in a training step
    act_tau: int = 16            # quantiles a car averages over to pick its action
    batch: int = 1024
    lr: float = 2.5e-4
    grad_clip: float = 10.0
    top_speed: float = 140.0     # m/s: no value may promise more road than this speed, held for ever, would cover
    target_every: int = 500
    steady_keep: float = 0.9995     # the best-driving cars use a running average of the network: this much is kept at each update     # training steps between copies to the target network
    reuse: float = 32.0          # times each transition is sampled, on average
    replay: int = 3_000_000         # decisions kept for a map several windows drive
    replay_small: int = 600_000     # and for a map only the roving window visits
    rotate_s: float = 300.0         # how long the roving window stays on each of its maps
    warmup: int = 20_000         # transitions before learning starts
    mirror: bool = True          # train on the left-right mirror image of half of each batch
    publish_s: float = 10.0      # seconds between sending new weights to the cars
    log_s: float = 30.0
    checkpoint_s: float = 600.0

    def max_time(self, length_m):
        return length_m / 15.0 + 30.0

    def to_dict(self):
        return asdict(self)
