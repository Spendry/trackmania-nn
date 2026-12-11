# Apex

A second driver for TrackMania Nations Forever, built from scratch on 2026-12-10 by Claude, Anthropic's AI model, from a brief by S. Pendry. It was a test of what Claude could build on its own against what could be built from S. Pendry's ideas, which is the first driver: the C# program in the folder above. So Claude did not read the first driver's brains, training code or rewards, and used it only as a time to beat. Apex lives in this folder and runs by itself.

Apex learns by reinforcement learning. Every car in every game window drives with the same network, and one learner trains that network on everything the cars have seen.

## Results

Times as of 2026-12-11, when training was stopped, after about 26 hours of training in all, spread over thirteen runs: over 2,200 hours of race time.

| Map | Record | First driver's best | Apex's best |
|---|---|---|---|
| Long Swirly (7,089 m) | 103.430 s (S. Pendry's own run) | 97.020 s, after 1,793 generations | **86.65 s** (86.68 s in training) |
| Long Test (12,315 m) | 224.750 s (S. Pendry's own run) | no finish | no finish; furthest 8,646 m (70%) |
| A01-Race (2,186 m) | 23.780 s | 24.680 s | **24.60 s** (24.70 s in training) |
| A02-Race | 15.280 s | 16.150 s | not driven |
| A03-Race | 18.230 s | 18.850 s | not driven |
| B03-Race | 24.320 s | 30.790 s | not driven |
| D02-Race | 45.030 s | no finish | not driven |

The first time in each row is the show window's best lap, driven by the network at normal speed with the picture on; the time in brackets is the best of the car that drives its best in training, at 20 times speed. It is the same network.

The campaign maps are the game's own, so Apex has no file to load them from: each window is put on one by hand, from the game's Solo menu. A01-Race has been driven. The other four have not.

### Long Swirly

Starting from nothing, with ten windows at ten times speed (run 1):

| Time training | Best-effort lap | |
|---|---|---|
| 53 s | first finish | |
| 4.4 min | 103.17 s | under the record run |
| 7.1 min | 95.67 s | under the first driver's best, at about 11 hours of race time |
| 23.7 min | 91.59 s | |
| later runs | 90.80, 90.14, 89.59, 89.49 s | |
| 11.7 hours, run `2026-12-10-0905` | **86.68 s** | |

In the 11.7-hour run `2026-12-10-0905` the best-effort car finished about 3,700 laps. 86.68 s is the fastest, and the last 200 of them had a median of 87.32 s. Before that run the lap it produced on demand was further behind its best. Through revision 6 its finishes averaged about 95 s and ran from 92 to 99 s, and that average did not move while the best lap fell (93.9, 94.2, 94.8, 95.1 and 95.0 s at the end of the runs of revisions 1 to 5). Revision 7 moved it: 19 minutes into its run, the last 40 best-effort laps averaged 92.0 s and ran from 90.4 to 93.9 s, and all 40 finished. Between 40 and 50 minutes the laps averaged 91.1 s, and the 89.49 s lap came at 47 minutes.

### Long Test: a map it was not trained on

- **No training there.** The network from 12 minutes on Long Swirly alone drove 3,018 m of Long Test (25%) on its first tries.
- **12 minutes there, one window.** Furthest 6,034 m (49%).
- **Both maps at once.** Furthest 6,352 m (52%), with Long Swirly no slower.
- **The hills.** Through revision 6 most best-effort drives ended between 2,600 and 2,800 m, on the first of a row of steep hills. The record run braked from 303 to about 190 km/h on the way up; the driver arrived at 300 to 316 km/h and took off. Revision 7 got it over: by 15 minutes into its run the usual best-effort drive ended at about 4,600 m (37%).
- **Not held.** From 25 to 40 minutes of that run the usual drive fell back to the first hill, ending between 2,500 and 2,700 m, and then recovered to 4,300 m and over. The same quarter of an hour holds the furthest drive so far: 8,646 m (70%), one drive that took 224.7 s and touched the walls 1,135 times.
- **Not finished.** The drives now end in a slow, twisting stretch between 3,900 and 4,600 m, which the record run took at 115 to 200 km/h, and at three places further on (near 5,480, 5,610 and 6,130 m). Every one ends with the car stopped against something, not off the road.
- **Lost again at the end.** The run went on to 98 minutes, and in its last quarter of an hour the usual Long Test drive fell from about 5,600 m to about 2,500 m while the learner's loss rose from 0.07 to 1.6. Its last network is set aside as `unsteady.pt`, and the network of the 89.49 s lap is the one to start from. Revision 8 has what was found.

So fast learning on a new map is shown on one unseen map only. A quarter of it came free from Long Swirly. Each thing Long Swirly never had (a hill to brake for, a hairpin) has had to be learned there.

### A01-Race

Run `2026-12-10-2052` put all ten training windows on A01-Race, starting from the network of the 11.7-hour Long Swirly run, and ran for 10.8 hours: 85 million decisions, about 950 hours of race time. Its first drives ended between 200 and 300 m of the 2,186 m. By 3 minutes the usual drive reached about 1,500 m, by 12 minutes about 1,700 m, and the first finish came at 11.4 minutes, in 34.53 s.

| Time training | Best-effort lap |
|---|---|
| 11.4 min | 34.53 s, the first finish |
| 29 min | 25.66 s |
| 34 min | 24.98 s |
| 1 hour | 24.82 s |
| 1.9 hours | 24.76 s |
| 5 hours | 24.70 s, the run's best in training |

The record is 23.78 s and the first driver's best 24.68 s. The show window's best came in the same minute as the 24.70 s lap: 24.60 s, driven by the network at normal speed. That is 0.08 s under the first driver's best and 0.82 s over the record.

The best-effort car finished 11,892 of its 12,895 drives (92%). From the second hour on, the median of its laps stayed between 24.88 and 24.94 s; the last 200 had a median of 24.96 s and ran from 24.78 to 29.25 s. 533 of its laps were under 24.80 s, and none under 24.70 s. Its last 5.7 hours brought no better lap.

The learner's loss sat higher here than on Long Swirly, with a median of 0.14 after the first ten minutes against 0.035 to 0.068 there. Between 8 and 10 hours it rose three times, to 0.27, 0.29 and 0.29, and fell back each time; by 10 hours it was 0.10 again. The checkpoint taken at the top of the first rise was saved as `unsteady.pt`, which is the guard of revision 8 at work, and the learner was never sent back. The driving held: the median best-effort lap was 24.87 s in the hour before the rises, between 24.95 and 25.04 s during them, and 24.91 to 24.92 s after.

## Running it

Apex needs Python 3.9 or later with PyTorch, built for the graphics card, and NumPy. The rest is Python's standard library. `start.bat` uses the Python named by `APEX_PYTHON`, or else the path on the first line of `apex\python.txt`, or else `python`, and stops with a message if it has no PyTorch. In the commands below `python` is that Python, and they are run from the project folder.

Only one program can hold a game window, so the first driver's trainer has to be stopped before Apex starts, and Apex before the first driver's trainer.

The short way is the all-in-one. Double-click `apex\start.bat`, or run it from the project folder:

```powershell
apex\start.bat
```

It does five things, in this order:

1. It looks for the game windows on ports 8500 to 8510 and opens the ones that are missing, through ModLoader, with the arguments the project's own launcher gives it. A new window stops at the game's sign-in, which is yours to do, so it waits there for Enter. The windows then load their maps themselves, except the game's own maps (A01-Race and the rest of the campaign), which you load by hand in each window from the Solo menu. A car whose window is not on its map waits, with the window's picture on, and starts by itself once the map is up.
2. It starts training in the open windows as a new run named for the date and time, such as `apex\runs\2026-12-10-1830`, carried on from the newest network any run has saved. Every training window drives the one map, Long Swirly unless `--map` names another.
3. It opens that run's dashboard in the browser.
4. It keeps the lowest-numbered window back as the show window.
5. As each training car starts driving, it makes that window small, 384 by 288, in the bottom right corner of the screen, and leaves the show window as it is. A training window has its picture off, so nothing is lost. `--big` leaves them their size, and `apex\windows.py restore` gives them back the size and place they had.

Ctrl-C in its console stops all of it: the network is saved and every car is parked, the show window's too. If the console then asks whether to end the batch job, either answer will do. `start.py` lists its options at the top: `--resume`, `--no-show`, `--show 8504`, `--from <network>`, `--fresh`, `--map`, `--no-launch`, and `--rovers 2`, which puts the last two windows on a second map (Long Test unless `--rover-maps` names another) for the same driver to learn.

Each start is a run of its own, in its own folder, so the dashboard shows what this start has done and nothing older. The driver carries over. The page does not. `apex\start.bat --resume` is the exception: it carries on the newest run from its checkpoint, in the same folder and on the same page.

The show window shows the driver on the main map at normal speed and with the picture on, while the other windows train without one. It starts by playing the run's best drive back. Training keeps that drive's controls and the race time each was given at, and the show window gives the game the same controls at the same times. After each playback it says whether the game repeated the drive: `played back: finished in 89.49 s, as it was driven`.

In the real game it has not repeated one. A lap driven at 20 times speed in a training window, played back at normal speed, kept to the lap's times for about 1,100 m and then left the road (see revision 8). So after two playbacks that fail, the window makes its own drives. The run's network drives one lap there, the best lap it has made there is played back on the next, and so on in turn. A lap made in the show window did play back as it was driven. A window can also show a run that has ended:

```powershell
python apex\show.py --run 2026-12-10-1830 --map "Long Swirly" --port 8500
```

The first driver's README records that the game repeated runs at 10 times speed and stopped repeating them at 50. Apex trains at 20, and whether its laps would play back if it trained at 10 has not been tried.

The parts also run one at a time. Train on the map the game windows already have loaded:

```powershell
python apex\train.py --map "Long Swirly" --run my-run --init "apex\runs\2026-12-10-1830\best Long Swirly.pt"
```

It takes the windows on ports 8500 to 8509 (`--ports` picks others), sets their speed, turns their picture off, and prints a line every 30 seconds. Without `--init` it starts from nothing. Ctrl-C stops it, saves a checkpoint and parks the cars; `--resume` with the same `--run` carries on. A checkpoint holds the network and not the memories, so a resumed run fills them again from nothing. `--show 8500` makes that window the show window, and `--open` opens the page in the browser. A resumed run is the same run, so its page shows all of it, from its first start.

While it trains, its dashboard is at http://localhost:8601/. `train.py` starts it and prints the address, the way the first driver's trainer does for its own page on port 8600. `--dashboard-port` picks another port, and `--no-dashboard` trains without the page. The page stops when training stops. To look at a run afterwards:

```powershell
python apex\dashboard.py --run 2026-12-10-1830 --open
```

Without `--run` it shows the newest run. `--open` opens the page in the browser as well.

Add windows that drive a second map, with the same driver learning both:

```powershell
python apex\train.py --map "Long Swirly" --run my-run --ports 8500-8508 --rover 8509,8510 --rover-maps "Long Test"
```

A roving window loads its map by itself, unless it is already on it. Given several maps, it moves to the next every five minutes.

Watch a saved network drive, at normal speed with the picture on, in a window the trainer isn't using:

```powershell
python apex\drive.py --map "Long Swirly" --net "apex\runs\2026-12-10-1830\best Long Swirly.pt" --port 8500
```

It takes the network again whenever training saves a better one.

Put every car back on its start line, after a trainer was closed without Ctrl-C:

```powershell
python apex\park.py
```

A car left in a race with nobody answering keeps its last controls. Window 8502 stopped answering that way on the first night, and was answering again about an hour later.

A map needs two things: a line through it in `apex\maps\<map>\line.txt`, and, to be loaded by a window, its `.Challenge.Gbx` under `Documents\TrackMania\Tracks\Challenges`. `prepare_map.py` copies the line from the project's `tracks\<map>\route.txt`, finds the map's file, and measures the road's height and the record run's speed and time along it from `tracks\<map>\wr.txt`.

## The dashboard

One page for one run, made for Apex: it shows the run that is training and nothing of any other. It reads the run's own files once a second and never talks to the game or to the trainer, so a fault in it cannot slow training or stop it.

From the top of the page:

- **The run.** How long it has trained, how many decisions and updates it has made and at what rate, the race time driven, how many windows are driving, and how many runs have finished.
- **Each map.** The best lap of this run, with the gaps to the record run and to the first driver; the usual lap; how many of the last 20 best-effort drives finished; the learner's error on that map's decisions. For a map it cannot finish yet, the furthest and the usual distance take their place.
- **Lap times** and **How far it gets.** Every best-effort drive as a dot, with the average or the middle of the last 20 and the best so far.
- **Track.** The map from above, with a dot wherever best-effort drives have ended.
- **Where runs end** and **Where the driving goes.** The runs that stopped short, for each 100 m of road, by kind of run; and the share of all driving that falls on each kilometre.
- **Speed along the road** and **Time against the record run.** The best and the latest best-effort drive set against the record run, every 20 m. Pointing at one of these charts marks the same place on the others and on the track.
- **The cars**, **Log**, **Learning** and **Runs.** Each window and what it is doing, what the cars and the learner have said, four figures from the learner, and the newest 200 runs. The show window has the last row of the cars table: what it is playing, and how its last playback ended.

"Last 10 min", "Last hour" and "All" pick the stretch of training shown. "Theme" switches between light and dark.

The trainer writes four things for the page: `cars.json` (which window is which car), `train.log` (each start and each new best lap), every best-effort drive's time and speed at each 20 m (the `.trace.json` files), and `episodes.csv` every two seconds, where it used to be every 30. The show window adds `show.log` and `show.json`, and a best drive's `.trace.json` also holds its controls, which the page leaves out. Nothing in how the driver drives or learns changed. The drives along the road exist only from the first start with the dashboard: in `general-v9` that was the restart at 50 minutes, so the best lap drawn there is the best since then and not the 89.49 s lap.

## How it works

### What the driver sees

124 numbers, 25 times a second of race time. None of them names the map or says how far along it the car is, so what is learned on one road carries to another.

- **The car (25 numbers):** its speed along each of its three axes, and how fast it is turning about each; how it is tilted; which wheels are on the ground and which are sliding; whether its body touched a wall; the controls it held last; how far it is from the line and at what angle to it.
- **The road ahead (48 numbers):** where the line is 2 m to 282 m further on, at 24 distances, as seen from the driver's seat.
- **Heights (25 numbers):** how far the car is above the road, and how much higher or lower the road is at each of those 24 distances.
- **The record's pace (26 numbers):** whether the map has a record run, how much faster or slower than the car that run was at this point, and how fast it was at each of those 24 distances. On a map without a record run these are all zero.

The line is a path from start to finish. The driver is never asked to follow it. Progress is measured along it, and it is the driver's only view of the road.

### What it can do

Twenty actions: five steering positions (full left, half left, straight, half right, full right), each with gas, no pedal, brake, or gas and brake together. It picks one every 40 ms of race time.

### What it is rewarded for

Meters gained along the line, and nothing else. There is no reward for speed, for staying near the line or for finishing, and no penalty for touching a wall: all of those already show up as meters gained or lost.

A run ends early when the car is 40 m from the line, gains less than 3 m in 2.5 seconds, or averages under 10 m/s after 12 seconds. Those endings are worth nothing more to the driver. The finish is not treated as an ending: the road is taken to carry on straight, so the driver keeps its speed over the line.

### How it learns

- **The network** is an implicit quantile network (IQN) with a dueling head: two layers of 512, and for each action the whole distribution of meters the car will gain from here, not just the average. It has about 0.6 million weights.
- **The learner** keeps the last 3 million decisions of a map on the graphics card and trains on batches of 1,024, with 4-step returns, a discount of 0.995 per decision (a horizon of about 8 seconds), double Q-learning and a target network.
- **Several maps at once:** each map has its own memory, and a batch takes from each in proportion to the square root of what it holds. A map that one window drives still gets a real share of the learning beside a map that nine windows drive.
- **Mirror images:** half of every batch is flipped left to right, so every corner is learned in both directions.
- **A steady network:** the learner also keeps a running average of the weights. The best-effort car drives with that average, and the saved best networks are the average, because the newest weights shift a little with every update.
- **Exploring:** on each map one car drives its best and the others take a random action between 1% and 10% of the time, each car a different share. Most random actions are a tap; one in four is held for 0.3 to 1.6 seconds. Four exploring runs in five drive their best to a point picked evenly along the road the driver can already reach, and explore only from there, so the exploring is spread along the whole road.
- **Paced runs:** on a map the driver cannot finish yet, some exploring runs lift or brake wherever the car is faster than the record run was, starting a few hundred meters before the place its best-effort drives usually end.

### What limits it

- **The processor.** Each game window keeps one processor thread busy whether or not it is driving. Ten windows, ten car processes and the learner fill all 16 threads at about 14 times normal speed.
- **Changing maps.** A window that loads a map by command can come back with a car that ignores the controls. It happened to window 8509 on its first load and to window 8510 on its fourth; 8510's first three loads, made while it was the window in front on the screen, drove straight away. Delete pressed in the window frees it. Window 8509 also freed itself, with nothing sent to it, some time in the next hour and a half. On 2026-12-10 the all-in-one had eleven newly signed-in windows load their maps, and nine of the ten training cars came back that way; all nine drove when Apex next tried them, five minutes in, and whether Delete was pressed in them is not known. So Apex loads a map only when a window is not already on it. A car that stands on its start line is tried under the gas for a moment. If it moves, standing was the driver's own choice and the run is kept. If it does not, Apex leaves that window alone at normal speed and tries again at longer and longer gaps, or at once when Delete is pressed in it.
- **Maps copied in while the game is open.** `B03-Race` and `D02-Race` were copied into the Challenges folder with the games running, and the load of `B03-Race` put the window back in the menus. Neither has been tried in a game started after the copy.
- **The game's state files.** TMInterface can save the whole state of a race to a file and load it back. Apex does not use them: see revision 4.
- **Estimates that run away.** In its last quarter of an hour `general-v9` unlearned Long Test, because the network's own estimates fed on themselves at one place on the map. Revision 8 bounds that and steps back from it. It does not remove the cause.
- **Signing in.** A game window opened from nothing stops at the game's sign-in. The all-in-one can open the windows, and training cannot start in them until someone has signed in at the computer.
- **Windows that close.** All seven open game windows closed at about 06:16 on 2026-12-10, four minutes after training had been stopped and the cars parked, with nothing sent to them since. Windows recorded three of them as crashes, at the same place in the game as a crash two days before. The cause is not known.

## What was reused, and what was built

Reused as it is:

- **TMInterface** and the **TrackmaniaNN link plugin** already installed in every window: the car's position, velocity, rotation, wheel contact, wall touches, checkpoints and finish time every 20 ms, the steering and pedals, the rewind to the start, and console commands (`set speed`, `set draw_game`, `map`).
- **The project's track importer:** the line through each map (`tracks\<map>\route.txt`), the record's time, and the record run's position every tenth of a second (`wr.txt`), which gives the road's height. Apex copies them into `maps\`.
- **PyTorch** and **NumPy**, for the network, the training and the graphics card. Both were already installed on the PC Apex was built on, so nothing was downloaded for it.
- **TrackMania ModLoader**, to open the game windows from the all-in-one, with the arguments the project's own launcher gives it.
- **The look of the first driver's dashboard page:** its colors, its layout and the shape of its small drawing helpers, because the Apex page was asked to match it. This is the one place Apex draws on the first driver's files, and it is the page only.

Built here:

- The client for the plugin (`game.py`), the line and progress along it (`track.py`), the inputs (`features.py`), the network (`model.py`), the car processes (`actor.py`), the learner and its memories (`learner.py`), and the scripts that train, watch, park and import (`train.py`, `drive.py`, `park.py`, `prepare_map.py`).
- The all-in-one start (`start.py`, `start.bat`), the show window (`show.py`), and the stand-in game they were checked against (`standin_game.py`).
- The dashboard (`dashboard.py`, `dashboard.html`): its server and every chart, with Python's standard library alone and no chart library.

The first driver's networks, training code, rewards and inputs were not read or used. Its best times, in `tracks\<map>\generations.txt`, are the benchmark.

## Files

| File | What it is |
|---|---|
| `start.bat`, `start.py` | the all-in-one: opens the missing game windows, then starts a new run (or carries on the newest), its dashboard and the show window |
| `train.py` | trains on one map or several |
| `show.py` | the show window: plays a run's best drive back in one window, or has the network drive there and plays its own best lap back |
| `windows.py` | makes the training windows small and gives them back their size; `windows.json` holds where they were until then |
| `standin_game.py` | a stand-in for game windows, to check the parts above with no game open; no result from it is a result |
| `drive.py` | drives a saved network in one window, to watch |
| `park.py` | puts every car back on its start line |
| `prepare_map.py` | brings a map in from the project's `tracks` folder |
| `dashboard.py`, `dashboard.html` | the page for a run, and the small server behind it |
| `config.py` | every setting |
| `game.py`, `track.py`, `features.py`, `model.py`, `actor.py`, `learner.py` | the parts described above |
| `maps\<map>\` | the line, the road's height, the record's pace and time along it, and the times to beat |
| `runs\<run>\` | each training run: `episodes.csv` (every run of every car), `train.csv` (a row every 30 seconds), `best <map>.pt`, `checkpoint.pt` (or `unsteady.pt`, when the loss was running away), the settings used, and what the dashboard reads besides: `car_<n>.log`, `train.log`, `cars.json`, the `.trace.json` drives |
| `axes.json` | which way round the game's rotation matrix is, found from the first cars' motion |
| `python.txt` | the path of the Python for `start.bat`, if it is not the one named by `APEX_PYTHON` or the `python` on the path |

`maps\`, `runs\`, `axes.json`, `windows.json` and `python.txt` are made on the PC Apex runs on, so the repository leaves them out. `maps\` also holds the record run's pace, which comes from someone else's replay.

## Revisions

Each revision was run for real and read before the next was written. Times are wall-clock; "best-effort" means the car that takes no random actions.

1. **The first complete version** (`swirly-v1`, 30 min). 73 inputs, Long Swirly alone, ten windows at ten times speed. Results are the Long Swirly table above. What it showed: the network's estimates were still rising at 30 minutes, every window was held to exactly 250 decisions a second by the game speed, and the learner was short of processor time beside twenty busy processes.
2. **One driver on several maps** (`general-v2`, 10.5 min). A memory per map, a roving window on Long Test, the reward scaled down ten times with the network converted to match, the target network refreshed four times as often, the learner at high priority, speed 14. Long Swirly 90.80 s; Long Test from 3,018 m to a furthest 5,608 m. `B03-Race` would not load.
3. **Sight of hills** (`general-v3`, 6.9 min). The road's height ahead as 25 more inputs, with the old network widened so that it drove the same at first. Long Test is hilly and the driver could not see a hill coming. Long Swirly 90.14 s; Long Test furthest 6,322 m.
4. **Saved starting places, withdrawn; long holds, kept** (`general-v4`, 2.8 min; `general-v5`, 9.4 min). Cars were to start from places saved along the road with TMInterface's state files, so the far end of a long map got practice. Within two seconds of the start four game windows closed (ports 8500, 8501, 8504 and 8507), and runs from a saved place left the road within 100 m. It was stopped and removed, and its network is not used. The cause was not proven; several windows writing one file is the likely one. The other half, random actions held for up to 1.6 seconds, stayed: `general-v5` gave the best lap, 89.59 s. Revision 7 found what the long holds cost.
5. **The record's pace, and a steady network** (`general-v6`, 3.9 min). 26 more inputs carry the record run's speed along the road, and the best-effort car drives with an average of the weights. The usual lap had not moved since run 1, and the hill on Long Test needs braking that the record run shows. In four minutes neither moved: usual lap 95.0 s, Long Test still ending near 2,700 m.
6. **Paced practice runs** (`general-v7`, 4.6 min; `general-v8`, 2.7 min). On a map it cannot finish, some exploring runs braked wherever the car was faster than the record run. It made them worse: 18 paced runs on Long Test averaged 1,002 m against 2,805 m for the best-effort drives, and none passed the hills. In `general-v7` window 8510 came back from a map load with a car that would not move, so that run has no Long Test driving at all. Added after it: a map is loaded only when needed, a stuck window is left alone and tried again, several windows can take the second map, and Ctrl-C parks every car.
7. **Exploring from where the driver gets to** (`general-v9`, read at 19.5 min and again at 54 min, and stopped at 98 min). Measured first: since the long holds of revision 4, an exploring run ended within seconds. At 10% random actions it covered 429 m of Long Swirly on average, where taps alone had covered over 5,000 m, and 38% of all the driving on that map was its first kilometre. Now most exploring runs drive their best to a point picked evenly along the road and explore from there, and paced runs start shortly before the place the driver usually ends, brake with half steering at most, and are never slowed below 90 km/h. After 19 minutes: exploring runs on Long Swirly cover 3,650 to 6,630 m on average, and 19% of the driving is on the first kilometre; the usual best-effort lap is 92.0 s, the first time it has moved, with a best of 90.37 s in this run; on Long Test 48 of 69 paced runs passed the hills, the usual best-effort drive ends at 4,604 m where it was about 2,750 m, and the furthest is 6,352 m. At 54 minutes: a best lap of 89.49 s, laps averaging 91.1 s in the ten minutes before a restart and 92.2 s in the four after it, and one Long Test drive of 8,646 m. The usual Long Test drive did not hold: it fell back to the first hill between 25 and 40 minutes, then recovered. The restart at 50 minutes was to add the dashboard, and it emptied the memories. The 48 minutes after it are read in revision 8.
8. **A bound on runaway estimates, the all-in-one start and the show window** (`2026-12-10-0824`, read at 30 min). Read first, from the 48 minutes `general-v9` ran after its restart: the loss sat near 0.07 until 31 minutes, was 0.20 at 40 and 1.6 at 48. Over the same time the usual Long Test drive fell from about 5,600 m to about 2,500 m, and from 44 minutes Long Swirly began to slip as well. The best lap stayed 89.49 s. The memory code was checked and is sound, and the inputs stay in range. The fault shows in what the network expects. At 2,212 m on Long Test, just before the first hill, the last network valued the road ahead at 1,340 m. The network of the 89.49 s lap valued the same place at 450 m, and about 400 m is all a car can gain there at that speed. Everywhere else tried, the two networks differ by 20 to 120 m, and by 230 m near Long Test's end. The likely cause is an estimate feeding on itself where few drives have been, in the air over the hill; Long Test's decisions are also replayed about 63 times each, against 26 for Long Swirly's. Four things changed. No estimate used as a target may be more than a car holding 140 m/s for ever would gain. The learner watches its own loss: once it has twenty minutes to judge by, the first ten of them steady, a loss of twice the usual sends it back to the weights of its last steady checkpoint, and it says so in the log. A checkpoint taken while the loss is half again over the usual is saved as `unsteady.pt`, so `checkpoint.pt` is always a steady one. Each map's own loss is logged. Tried on the records of the earlier runs, the rule fires once, at 38.7 minutes of that session, when the loss was 0.17; it is silent for a run's first twenty minutes, which is longer than eight of the ten runs lasted. The same revision added the all-in-one start, the show window and the one-run dashboard, which change nothing in how the driver learns. They were checked against a stand-in for the game (`standin_game.py`), a small program that speaks the plugin's messages and moves a toy car along a map's line, because every game window had closed by then (see "What limits it"). On the stand-in the start found its windows, the page showed the new run alone, the show window played each best drive back to the hundredth of a second, went over to the network when the stand-in was made unrepeatable, and Ctrl-C saved the network and parked every car. The first run in the real game, `2026-12-10-0824`, started from the 89.49 s network in eleven windows the all-in-one had opened: eight on Long Swirly, two on Long Test and one for show. Read at 30 minutes, after 2.8 million decisions: the best lap is 89.55 s, driven 4 minutes in, so 89.49 s stands. All 154 best-effort laps finished, half of them under 90.9 s. Long Test is unfinished, with its furthest drive at 6,749 m and its usual one near 5,800 m. The loss held at 0.06, so the guard had nothing to do and is still untried in the game. Three things went wrong, none of them in the learning. Nine of the ten training cars came back from their map load ignoring the controls, so for five minutes one car did all the driving. The show window could not repeat a lap: nine playbacks of four laps all left the road between 1,089 and 1,642 m, and the one that was measured kept to its lap's times for 1,140 m first. And seven cars were set aside for 20 to 60 seconds as not moving, all at once and all on Long Swirly, which points at the network and not at the windows. The fixes went in at 30 minutes and the run was carried on (`start.py --resume`). A car that stands on its start line is now tried under the gas. Within three minutes that showed one car standing by the network's own choice; such runs used to be thrown away, so nothing taught the network otherwise, and they are kept now. A stuck window is tried again the moment Delete is pressed in it. The show window, after two playbacks that fail, has the network drive a lap and plays its own best lap back in turn: its first lap, 91.70 s, played back as it was driven. The run was stopped at 40 minutes, after 4.07 million decisions and 732 finishes, with 89.55 s still its best lap, because Long Swirly alone is wanted from here on. The all-in-one now trains the one map unless `--rovers` asks for a second, and the next run, `2026-12-10-0905`, carried this one's network on in ten windows. The two windows that had been on Long Test loaded Long Swirly by command, and both came back ignoring the controls. That run, on Long Swirly alone, ran for 11.7 hours and 90 million decisions. The best lap came down from 89.55 to 86.68 s, most of it in the first nine hours, and the show window's own best lap was 86.65 s. After its first ten minutes the loss stayed between 0.035 and 0.068, so the guard never stepped in.
9. **A01-Race, loaded by hand, and small windows** (`2026-12-10-2052`, 10.8 hours). The campaign maps have no file for the `map` command to load. A car whose window is not on its map now waits, with the window's picture on, until the map is loaded by hand, and then drives. The all-in-one makes each training window small once its car is driving. How the driver drives and learns is as in revision 8. Started from the Long Swirly network, it finished A01-Race at 11 minutes, reached 24.82 s at an hour and 24.70 s at five, and the show window drove 24.60 s, under the first driver's 24.68 s. The guard saved one checkpoint as `unsteady.pt` and never had to step back. The A01-Race section above has the rest.
