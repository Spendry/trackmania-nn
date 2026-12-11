# Trackmania NN

> Part of my [portfolio](https://github.com/Spendry/portfolio).

A small neural network that learns to drive in TrackMania Nations Forever by evolution: each generation, the best brains are kept and the rest are replaced by mutated copies of them. The network has backpropagation too, but the drivers don't learn by it. Evolution uses it to size its mutations, and a second network can use it to learn what makes a car gain speed (see "Backpropagation").

The network in `NN.cs` started as a hand-typed copy of the one in John Sorrentino's [Neural-Network-Evolution-Sim-Tutorial](https://github.com/john-sorrentino/Neural-Network-Evolution-Sim-Tutorial). That repository has no license, so the network was then written again in this project's own code. The ideas are the tutorial's, and none of its code is here. The way the game is run (TMInterface inside TrackMania ModLoader, several low-graphics windows, each on its own port) follows the [Linesight](https://github.com/Linesight-RL/linesight) project's setup; the plugin here was written from TMInterface's own documentation.

There are two places to train:

- **The sim**: a top-down 2D track in a window, where 50 cars drive at once and can run hundreds of times faster than real time.
- **The game**: TrackMania Nations Forever, in as many game windows as the computer can run, each driving one car. The game waits for the brain at every step, so it can also run faster than real time.

Both feed the brain the same inputs, so a brain trained in the sim can be loaded into the game and keep learning there.

The `apex` folder holds a second driver, Apex, written in Python by Claude, Anthropic's AI model, from a brief by S. Pendry. It was a test of what Claude could build on its own against this driver, which is built from S. Pendry's ideas, so Apex was designed without reading this one's brains or training. It learns by reinforcement learning with PyTorch, and uses this project's plugin, its map importer and its best times. Its best laps so far are 24.60 s on A01-Race, against 24.68 s here and a record of 23.78 s, and 86.65 s on Long Swirly, against 97.02 s here. It has [its own README](apex/README.md).

## Contents

- [What you need](#what-you-need)
- [Setting up, once](#setting-up-once)
- [Your first track, step by step](#your-first-track-step-by-step)
- [Training in detail](#training-in-detail)
- [The sim](#the-sim)
- [How the brain works](#how-the-brain-works)
- [Backpropagation](#backpropagation)
- [How the program talks to the game](#how-the-program-talks-to-the-game)
- [Files](#files)
- [Changing things](#changing-things)
- [When something goes wrong](#when-something-goes-wrong)

## What you need

A Windows 10 or 11 PC: the game and TMInterface run only on Windows. Everything here is free.

| What | What it's for | Where to get it |
|---|---|---|
| This project's folder | The program, the game plugin and the dashboard page | Copy or unzip the whole folder this README is in |
| The .NET 10 SDK | Builds and runs the program | In PowerShell: `winget install Microsoft.DotNet.SDK.10`, or from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) |
| TrackMania Nations Forever | The game | The [Steam page](https://store.steampowered.com/app/11020/TrackMania_Nations_Forever/), or the plain installer, [tmnationsforever_setup.exe](https://nadeo-download.cdn.ubi.com/trackmaniaforever/tmnationsforever_setup.exe) |
| TrackMania ModLoader (TMLoader) | Starts the game with mods, in as many windows as you ask for | [tomashu.dev/software/tmloader](https://tomashu.dev/software/tmloader/) |
| TMInterface 2.1 or newer | Lets the program read the car and drive it | Added from inside ModLoader in step 3 below; there is nothing else to download |
| A world-record replay (optional) | Comparing runs with the record, and the myth | The map's page on [TMNF-Exchange](https://tmnf.exchange/tracksearch?query=); see "Comparing with the world record" for which replay to take |

The sim needs only the project folder and .NET. ModLoader runs its own up-to-date copy of the game on top of either install, so the Steam version needs no extra patch.

Each game window is a whole copy of the game. Ten training windows and a show window run on a desktop PC; on a smaller one, start with four and add windows while each generation still gets faster.

## Setting up, once

### 1. The project folder

Put the folder anywhere; a path with spaces is fine. Open PowerShell in it: in File Explorer, open the folder, type `powershell` in the address bar and press Enter. Every command in this README is run from this folder.

Build it once to check that .NET works:

```powershell
dotnet build
```

It should end with `Build succeeded`. From then on, `dotnet run` builds again by itself whenever the code has changed.

### 2. The game

1. Install TrackMania Nations Forever. Start it once on its own and create your player profile, then close it.
2. Run `TmForeverLauncher.exe` in the game's install folder. For Steam that is usually `C:\Program Files (x86)\Steam\steamapps\common\TrackMania Nations Forever\`; for the plain installer, `C:\Program Files (x86)\TmNationsForever\`. Under the display settings, pick windowed mode, the lowest resolution and the lowest graphics quality. Small, plain windows let more of them run at once.

### 3. ModLoader and TMInterface

1. Install ModLoader from its page. It installs to `%LocalAppData%\TMLoader\`. If it asks where the game is, give it the install folder from step 2.
2. Open ModLoader. Its TrackMania Nations Forever profile is called `default` and starts with no mods: add TMInterface to it. ModLoader adds CoreMod with it, which TMInterface needs. Without TMInterface in the profile, the game starts normally but nothing can connect to it. Afterward, the profile's file, `%LocalAppData%\TMLoader\database\TmForever\profiles\default.yaml`, lists both.
3. If you installed ModLoader somewhere else, tell the program where `TMLoader.exe` is, then open a new PowerShell window so it takes effect:

   ```powershell
   setx TMNN_TMLOADER "D:\Games\TMLoader\TMLoader.exe"
   ```

### 4. Check that it all connects

```powershell
dotnet run -- --game launch 1
```

This copies the plugin, `TrackmaniaNN.as`, to `Documents\TMInterface\Plugins\` and opens one game window through the `default` profile. Every `--game` command copies the plugin again when it is missing or has changed, so edit the one in the project folder, not the copy. A window loads a changed plugin only while it is showing, so after a change, restore every minimized window once; each drops the program for a moment while it reloads, and its car runs again. In the window:

- The title bar should say `TrackMania Modded Forever` and name TMInterface.
- In TMInterface's settings, under Plugins, `TrackmaniaNN link` should be listed and enabled.

If either is missing, see "When something goes wrong". Leave the window open for the first track.

### Where everything ends up

| Where | What |
|---|---|
| The project folder | The code, `dashboard.html`, and the files every map shares: `axes.txt` (after the first recording), `tried.txt`, and the sim's `best.brain` |
| `tracks\<map>\` in the project folder | Everything for one map: its line, its brains, its world record and its history (see "Files") |
| `Documents\TMInterface\Plugins\TrackmaniaNN.as` | The copy of the plugin the game runs, put there by the program |
| `Documents\TrackMania\Tracks\Replays\` | The game's replays of the best runs, saved by the show window (see "Replays of the best runs") |
| `%LocalAppData%\TMLoader\` | ModLoader, its copy of the game, and its profiles |

## Your first track, step by step

These steps use A01-Race, the first map of the White series in the game's Solo menu; any map works the same way.

The only file a track needs from you is a replay of the map (a `.Replay.Gbx`): the world record, or a run of your own saved from the game. A replay carries a whole copy of its map, so the program never needs the map's own file (the `.Challenge.Gbx`). The short way, with one replay and nothing else, is under "Another track" below.

### 1. Load the map

In the window from setup (or a new one: `dotnet run -- --game launch 1`), pick your profile if the game asks, and load the map from Solo.

### 2. Record your line

```powershell
dotnet run -- --game record A01-Race
```

Name the track after the map, as the game shows it, so a world record imported with `--game wr` lands in the same folder (see "Comparing with the world record"). With one window open on your map, drive one clean run to the finish. Every 2 m of your drive becomes a point on the racing line, and each checkpoint you pass is noted (the finish counts as the last one). Restarting starts the recording over. When you cross the finish, it saves `tracks\A01-Race\route.txt`. Recording a track again replaces its route.

Then, the first time only, keep your hands off the keyboard: the car drives itself for about two seconds, straight and then turning right. That measures which way is forward and which is right in the game's coordinates, and saves the answer to `axes.txt`. The sim needs it to draw your track the right way round, and the game training needs it to steer. To measure it again later, run `dotnet run -- --game calibrate` with a window open on a map with a straight start.

#### Or use someone else's run

If you'd rather not drive the map, or it is too hard to finish cleanly, make the line from a replay instead. On the map's page on [TMNF-Exchange](https://tmnf.exchange/tracksearch?query=), look for a run at one of the medal times and download it. Not every map has one, so if you can't find one, take one of the slowest runs on its leaderboard. Then:

```powershell
dotnet run -- --game route "$HOME\Downloads\D02-Race_someone(00'58''20).Replay.Gbx"
```

This needs no game window. It reads the replay and saves its path as the track's `route.txt`, with its checkpoints and its time, in the folder named after the map. It replaces any route already there. The replay doesn't need to be fast, since training soon finds a faster line (see "Grading along the fastest line"), but it should be clean. The brains steer by this line, and a run ends once the car is 90 m from it. A replay that wobbles or bounces off walls makes a poor line to steer by, and one that takes a shortcut starts the brains on the shortcut.

If the track already has a world record (import it first: see "Comparing with the world record"), it says how far the record's path gets from the new line. When the record leaves it by more than 90 m, as it can where the record takes a shortcut, no car can drive the record's way. A line through the shortcut is then the only way to train on it.

Without `axes.txt`, the first training run calibrates before it starts (see "Opening game windows"), so a first track made this way still gets it.

#### Or let the map make it

Training can also start from the map alone, with no run from anyone. `--game map` takes the map's file, or any replay of the map:

```powershell
dotnet run -- --game map "$HOME\Downloads\D02-Race.Challenge.Gbx"
```

This reads the map's blocks and joins their roads into a line from the start, through every checkpoint, to the finish (see "The line from the map"). It saves the line as `map_line.txt`, and as `route.txt` too when the track has no line yet. The brains then steer by a line nobody drove. A world record imported afterwards stays the myth, seen only in visions. Importing the record first does the same thing without the map's file: on a track with no line yet, `--game wr` makes the line from the map inside the replay. That is the better order when you have a record, because the record then helps the line in the few places where the blocks can't say which way to go (see "Where the record shows the way").

It works on all nine maps it has been tried on: A01-Race, A02-Race, A03-Race, B03-Race and D02-Race, and four harder ones, C03-Acrobatic, C08-Obstacle, D12-Speed and D13-Race. A map built in the game's editor is read the same way: on one 12 km long, with 24 checkpoints, the blocks join the whole way. When it can't join the road on a map, it names the checkpoint it couldn't reach. Import the map's record, which fills such a gap, or record a line or use a replay for that map.

### 3. Import the world record (optional)

Download the map's record from TMNF-Exchange ("Comparing with the world record" says which one), then import it:

```powershell
dotnet run -- --game wr "$HOME\Downloads\A01-Race____.Rollin(00'23''78)OMFG.Replay.Gbx"
```

It goes in the same folder, `tracks\A01-Race\`, since it is named after the map. Training then compares each generation's best with the record, and the record's line becomes the myth. The replay also carries a copy of the map, so the map's blocks are saved with it, and a track with no line yet gets its line from them. See "Comparing with the world record", "The myth" and "The map's blocks".

### 4. Pre-train in the sim (optional, recommended)

```powershell
dotnet run -- --headless 200 A01-Race
```

A good starting brain saves hours in the game. Record first, so `axes.txt` exists: without it the sim may build your track as its mirror image, and the brain would learn every turn the wrong way round. The sim's car isn't tuned to the game's car, so expect the game to need more training after this.

### 5. Open the training windows

Close the window from step 1 first, so the ports start again from 8500. Then open eleven: ten that train, on ports 8500 to 8509, and one for the show window, on port 8510:

```powershell
dotnet run -- --game launch 11
```

Load the map in each window as it comes up, and leave the windows showing (covered by other windows is fine, minimized is not) until training has started.

### 6. Start training

```powershell
dotnet run -- --game train A01-Race --windows 10 --population 40 --speed 10 --no-draw --follow-best --show | Tee-Object -FilePath tracks\A01-Race\train.log
```

That is 40 cars a generation across 10 windows, the game at 10 times real time with drawing off, runs graded along the fastest finish so far, the best brain shown in the eleventh window, and the console also saved to the track's `train.log`. "Training options" explains each part. With fewer windows, open one more than you train with, and change `--windows` to match: `--game launch 5` and `--windows 4`.

Each generation takes about as long as four or five runs of the map: every window drives a car, then the next, until all 40 have driven. The first generation starts from the sim's `best.brain` if you made one, or from random brains.

Once the first generation's line prints (`== gen 1 best: ...`), every car is driving and you can minimize the windows: they keep running. With all eleven minimized, training kept its pace of about 9 seconds a generation on A02-Race and the show window kept finishing runs.

A window minimized outside a race, such as one still in the menus, takes no new run. The plugin picks up the program from the game's drawing or from its race, and such a window has neither: training waits, and after 10 seconds the console names each such port (`port 8501: no car steps for 10 seconds (it sends nothing)`). Restore the windows and training starts; each car that was waiting runs from the start.

Plugin 1.0 picked up the program only from the drawing, so with it every minimized window had to be restored before training started, after Ctrl+C too. Plugin 1.1 also picks it up from the race, so windows left minimized in a race after Ctrl+C take the next training run without being restored: on A02-Race, with all eleven minimized, the next run connected every window and went straight to its first generation. A window still running plugin 1.0 has to load 1.1 first, which it does only while showing (see "4. Check that it all connects"). Plugin 1.3 also says when the car's body touches a wall (see "Wall hits"); a window that hasn't loaded it yet trains as before, with no wall hits counted.

### 7. Watch it

- **The dashboard**: open [http://localhost:8600/](http://localhost:8600/) in a browser. It shows every car as it comes in, the times, the leaderboard place, the track, the band and the myth. See "The dashboard".
- **The show window**: the eleventh window plays the fastest run so far back at normal speed, as it was driven. See "The show window".
- **Replays**: the track's first finish and each faster one after it are saved as they were driven. The show window plays the fastest back, and has the game save its own replay of it. See "Replays of the best runs".
- **The console** prints a few lines after each generation: its best run, the comparison with the record, the explorer and the band. A line starting `repeat:` or `port ...: no car steps` needs a look; see "When something goes wrong".

### 8. Stop, and carry on later

Ctrl+C in the console stops training. The game windows stay open, and the plugin waits for the next connection. Run the same command again to carry on (if it waits on minimized windows, restore them; see step 6): it starts from the track's `game_best.brain`, keeps counting generations, and the dashboard keeps the track's history. Stopping loses at most the generation that was running. If a window closes in the middle of a run, that car runs again once the window is back.

While training runs, another `dotnet run` command can't rebuild the program, so add `--no-build` to it, as in `dotnet run --no-build -- --game show --port 8510`.

### Another track

A new map needs one file from you: a replay of it. Import the map's world record (see "Comparing with the world record"); it prints the map's name:

```powershell
dotnet run -- --game wr "$HOME\Downloads\A02-Race_record.Replay.Gbx"
```

A replay carries a whole copy of its map. So this one command saves the record, reads the map's blocks, and makes the track's line from the map, since the track has none yet (see "The line from the map"). Training can start straight after it, and the map's own file is never needed. A run of your own that you saved from the game is imported the same way, and is then what this README calls the record.

The game has to have the map too, to load it in its windows. Its own maps are in the Solo menu.

To steer by a line you drove in place of the map's, open one window, load the map, and record your line under that name:

```powershell
dotnet run -- --game record A02-Race
```

Or make the line from someone else's replay with `--game route` instead (see "Or use someone else's run"). Either one replaces the line from the map.

Then train with the track's name in the command; the rest is the same as on A01-Race:

```powershell
dotnet run -- --game launch 11; dotnet run -- --game train A02-Race --windows 10 --population 40 --speed 10 --no-draw --follow-best --show | Tee-Object -FilePath tracks\A02-Race\train.log
```

Everything else for the new map is made in its folder as training goes: `best_speeds.txt` for input 14, `best_line.txt` with `--follow-best`, `top_lines.txt` for the band, `game_best.brain`, `generations.txt`, `stats.jsonl`, `leaderboard.txt` and `brains/`. Nothing of another track's is changed, and each map's leaderboard place is from its own leaderboard. The show window drives the new track's brains. `axes.txt` is shared, since the car is the same on every map.

The new track starts from the newest `game_best.brain` of the other tracks, so it starts from what the car learned last. To go back to A01-Race later, name it again: `--game train A01-Race` continues from its own `game_best.brain`.

## Training in detail

### Training options

The track is named first; leave it out and training uses the track trained most recently. A brain file after it is the brain to start from (see "Which brain it starts from").

- `--windows 4` uses the windows on ports 8500 to 8503. Each window drives a different car of the generation, so four windows get through a generation about four times as fast.
- `--speed 4` runs the game at four times real time. The game waits for the brain at every step even then, so a higher speed only goes as fast as the computer can keep up. At speed 50 the game stopped repeating runs exactly, and at speed 10 it repeats (see "Runs that don't repeat"), so 10 is the speed to use unless a test shows a faster one repeats too.
- `--population 40` sets how many cars make up a generation (20 unless you say). With many windows, a bigger generation keeps them busy: a generation ends only when its slowest car does, and a window with no cars left waits at the start until then. The best tenth of each generation (at least 4) survive unchanged.
- `--no-draw` tells the game to skip drawing the picture (TMInterface's `draw_game` setting), so the windows show nothing but the physics runs faster. Leave it out and the windows draw again. Like `--speed`, it takes effect only while a window is in a race: the menus and the game's sign-in screen keep their picture and run at normal speed, so you can click through them.
- `--follow-best` grades runs along the fastest line found so far instead of your recorded one (see "Grading along the fastest line" below).
- `--big-jumps 0.25` sets the share of each generation that is mutated harder (0.25 unless you say; 0 turns it off). See "Big jumps" below.
- `--mutation judged` turns the judge on: mutation is still sized by how much each weight matters to the driving, and it is also aimed at the driving that lost time. `--mutation plain` turns the sizing off (`sized` unless you say). See "Sized mutation" and "The judge" below.
- `--taught 3` has the gains net teach three children of each generation in place of mutating them (0 unless you say). See "The gains net" below.
- `--explorers 1` sets how many cars that took a different line are kept for breeding each generation, besides the best tenth (1 unless you say; 0 turns it off). `--explore-gap 3` sets how far, in meters, a car must go outside the band to count (3 unless you say). See "Exploring other lines" below.
- `--dashboard-port 8600` sets the port of the dashboard page (8600 unless you say), `--no-dashboard` turns it off, and `--car-lines` prints each car's result in the console as well. See "The dashboard" below.
- `--tech-reward 0.5` sets the share of the time a driving technique gains that is paid as a bonus (0.5 unless you say; 0 turns it off). See "Technique rewards" below.
- `--punish 0.5` sets the share of the time a finish lost to speed given up for nothing that is taken off its score (0.5 unless you say; 0 turns it off). See "Punishments" below.
- `--wall-hit 0.02` sets what each hit on a wall takes off a run's score, in seconds of finish time (0.02 unless you say; 0 turns it off). See "Punishments" below.
- `--no-leaderboard` stops training looking up the map's leaderboard on TMNF-Exchange. See "The leaderboard" below.
- `--no-myth` turns the myth off, and `--myth-test 20` sets how often the best brain is tested with and without it (every 20 generations unless you say; 0 never). See "The myth" below.
- `--show` uses one more window, after the training ones, to play the fastest run so far back at normal speed with the picture on. See "The show window" below.
- `--map MyTrack.Challenge.Gbx` sends TMInterface's `map` command to every window that is in the menus, so the windows load the map themselves. Name the map's file as it is under `Documents\TrackMania\Tracks\Challenges\`. A map you built in the editor is in `My Challenges` there: `--map "My Challenges\Long Test.Challenge.Gbx"`. Without `--map`, load the map in each window yourself. A map loaded by the command can leave the car frozen at the start until you press Delete in that window, and on Long Swirly it did in every training window (see "When something goes wrong").

### Opening game windows

`--game launch 4` starts four windows through ModLoader's `default` profile, on ports 8500 to 8503. For another ModLoader profile, name it after the count: `--game launch 4 myprofile`. `--port 8510` starts the numbering somewhere else, for adding a window next to ones already open: `--game launch 1 --port 8510` opens one window on port 8510.

To open the windows and start training in one line, with no windows open yet:

```powershell
dotnet run -- --game launch 11; dotnet run -- --game train A01-Race --windows 10 --population 40 --speed 10 --no-draw --follow-best --show | Tee-Object -FilePath tracks\A01-Race\train.log
```

Training waits while the windows start. Load the map in each window as it comes up, or add `--map` with the map's file name to have every window load it. A window that is still starting, or waiting at the game's sign-in screen, is named after 10 seconds. Pick your profile or continue offline in it; with `--map` its map then loads once it reaches the menus. If `axes.txt` is missing, the first window calibrates before training starts, the same way recording does.

### What happens in a run

Each car starts from the beginning of the map (the plugin rewinds the game to the saved start) and drives until it finishes, stalls for 3 seconds, ends up more than 90 m from the line, or runs out of time (one second for every 20 m of route, at least 30 seconds: about 110 seconds on a 2.2 km map). The 90 m distance is wide on purpose, so that a shortcut away from your line can still pay off. Each car's result goes to the dashboard; the console prints the lines after each generation. After every generation (20 cars unless you set `--population`), its best brain is saved to the track's `game_best.brain`, and the next generation is bred from the best tenth (at least 4).

`| Tee-Object -FilePath tracks\A01-Race\train.log` at the end of the command keeps what the console prints: it still shows in the console and is also written to the track's `train.log`, to read later. Each run replaces the file; `-Append` adds to it instead.

### The dashboard

Training opens a page with charts of the run so far, updated every second. Open it in a browser while training runs:

```
http://localhost:8600/
```

It shows:

- The generation count, the best time on the track and its gap to the world record, its place on the map's leaderboard (see "The leaderboard"), your own recorded run (its time, how far the nets are ahead of it or behind, and its place on the leaderboard), how many cars finished, the band, how many repeat checks matched, and how many generations an hour.
- Each generation's best time, the median finisher's time and the best so far, against the record and your run.
- The share of each generation's cars that finished.
- The leaderboard (see "The leaderboard"): the place, the share of players slower, how far the next place up is, how many places this session has gained, and the gap to 1st and to the record you imported; a chart of the place over the generations; how many players finished in each tenth of a second, with the track's best marked; and a table of the time each round place takes (500th, 100th, 10th, 1st and so on) and how far the track's best is from it.
- Technique rewards (see "Technique rewards"): how many finishers gained time with a technique each generation, and which, with the most time one gained; and for each technique, how many times a car gained with it over the generations shown. A tile gives the last generation's count, and the table a column.
- Punishments (see "Punishments"): how many finishers lost speed for nothing each generation. Hovering gives how much they lost on average, how many of the kept brains did, and what the generation's best run lost and where. A tile gives the last generation's count, and the table a column. Under it, wall hits: how many times a car hit a wall each generation, on average over all its cars. Hovering gives how many cars hit one, how many of the kept brains did, and where the generation's best run did. A tile and a table column give the same number.
- The generation running now, car by car, as the cars come in: how far each got, and which were big jumps.
- Everything the console prints, newest first.
- The track from above, over the map's blocks: your run (the line you recorded, or made from a replay or the map, `route.txt`), the band, the kept lines, the best line, the last generation's best run, the explorer and the world record. The blocks are squares, one per 32 m cell, colored by kind (road, banked road, dirt, platform and circuit, tube road), with the start, checkpoints and finish outlined; where blocks are stacked the square is darker. Hovering over a block names it and gives its height (see "The map's blocks"). Each layer can be turned off, and Flip mirrors the map if it looks the wrong way round.
- Along the route: how far the last generation's best is behind the record, its speed against the record's and input 14's, and the band's width. Hovering over these charts, or over the map, marks the same place on the map.
- The myth: the kept brains' trust in it, the best brain's trust along the route, visions per car, time in its shadow, how much the best brain's weights listen to it, and the myth test. On the map, the record's line fades where the best brain doesn't trust it.
- A table of the generations.

Last 50, Last 200, Last 1000 and All choose how many generations the charts show. Each generation is also added to the track's `stats.jsonl`, so the page shows the track's history from earlier training runs too, from the run that first had the dashboard on.

With the dashboard on, the console no longer prints a line per car, since the page shows them; `--car-lines` prints them too. The page itself is `dashboard.html`, read from the project folder each time it loads, so a change to it shows on the next reload without restarting training. If port 8600 is taken, training says so and goes on without the page; `--dashboard-port 8601` uses another.

### The show window

With `--show`, one more game window shows the fastest run so far, over and over, at normal speed and with the game drawing, so you can watch it in the real game while the other windows train without a picture. It is the window after the training ones: with `--windows 10`, port 8510, so open eleven windows. If ten are already open, add the eleventh with `dotnet run -- --game launch 1 --port 8510`; a plain `--game launch 1` would open a second window on port 8500.

It plays the run back. Training saves what the car was given at every step of a track's first finish, and of each faster one after it (see "Replays of the best runs"). The show window gives the game the same steering, gas and brake at the same race times, and the game drives the run itself again. When training saves a faster run, the show window switches to it at the start of its next run, and prints `show: now playing back ...`. After each run it prints the result, and the comparison with the world record if the track has one:

```
show: B03-Race_35.210s.run.txt: FINISHED 35.210s, as it was driven
```

If the car is ever more than 0.25 m from where the recorded run was at the same race time, the line says when it left the run instead. That hasn't happened in the game yet. On B03-Race, a 35.210 s run driven at speed 10 in a training window was played back 22 times in the show window at speed 1, and finished in 35.210 s each time.

Until the track has a run to play back, the show window drives the newest brain in the track's `brains/` folder instead (see "Saved brains" below), and prints `show: now driving ...`. A brain driven again doesn't always drive as it did in training (see "Runs that don't repeat"), which is why a run is played back once there is one. It drives each brain with the band and the speeds of input 14 that the brain drove its best run with, saved beside it (see "Saved brains"), so it sees the inputs it was trained with. The band and speeds files of the track keep changing as training goes, and a brain driven with a newer band can crash where it didn't: on A02-Race, the brain saved at 16.150 s finished in 16.150 s in the show window, then stalled at 94% in every run after the first generation added a line to the band. While the newest saved brain is one from before brains kept their band, the show window drives each generation's best instead (the track's `game_best.brain`, which is saved every generation with the band and speeds it drove with), and says so; a new best switches it back to the saved brains. A brain from before then, named with `--game show`, gets the track's current band and speeds.

To show an older run or a brain instead, or to watch without training, see "Watching a brain without training". The game's own replay of each run is kept too; see "Replays of the best runs".

### Watching a brain without training

```powershell
dotnet run -- --game drive A01-Race
```

Replays the track's `game_best.brain` over and over in the first window, with no evolution, printing each run's result. Name a brain file after the track to drive that one instead. A brain with its band and speeds saved beside it drives with them; another gets the track's current ones.

```powershell
dotnet run -- --game show
```

Plays back the fastest run of the track trained most recently (or of the track you name) in the window on port 8500 at normal speed, switching to faster ones as training saves them, the same as `--show` does during training. Before the track has a run, it drives the newest saved brain. Name a run file to play that one back, or a brain to drive it, such as the first saved brain, to see how the driving has changed:

```powershell
dotnet run -- --game show A01-Race tracks\A01-Race\replays\A01-Race_24.650s.run.txt
```

```powershell
dotnet run -- --game show A01-Race tracks\A01-Race\brains\gen000001_24.700s.brain
```

`--port 8510` uses another window, for example one opened next to a training run that has no `--show`. While training is running, add `--no-build`, since the build can't replace the program that training is using:

```powershell
dotnet run --no-build -- --game show --port 8510
```

### Which brain it starts from

- `--game train A01-Race` starts from the track's own `game_best.brain`, so it continues from the last training on that map. A track with none yet, such as a new map, starts from the newest `game_best.brain` of any other track, so it starts from what the car learned last. With none anywhere, it starts from the sim's `best.brain`, and failing that from random brains. The console says which file it started from.
- `--game train A01-Race best.brain` starts from the sim brain instead.
- `--game train A01-Race tracks\A01-Race\brains\gen000229_24.680s.brain` starts from one of the track's saved brains.

Only that one brain carries over: a new run fills its first generation with it and mutated copies of it. The track's `game_best.brain` is saved after every generation, so stopping loses at most the generation that was running.

A brain saved by an older version has fewer inputs (9 before the memory inputs, 15 before the slide angle, ground and vertical speed inputs, 18 before the band inputs, 20 before the myth's, 23 before the rays) and 2 outputs instead of 3. It still loads: the program adds the missing inputs with zero weights, adds the separate brake output switched off, and says so. A zero weight means the input changes nothing, and the switched-off output never brakes, so the brain drives exactly as it did. Mutation then gives the new weights values, and the ones that help survive. The search count starts again from 0 the first time, because the network is a new size.

### Saved brains

The track's folder also keeps the best brains of its training, in `brains/`. Generations are counted across every training run on the track, since each run starts its own count at 1. Whenever a generation's best beats every run before it on the track (a faster finish, or before anything finishes, a better score), its brain is saved as, for example, `gen000123_24.650s.brain`: the generation, then its time. The count and the best time so far are kept in `generations.txt`, so a new training run only saves a brain once it beats them.

Only 12 brains are kept: the first, the 10 newest, and the one nearest halfway between the first and the newest, so there is always a starting point, a middle and the recent ones to compare.

Beside each brain are the inputs that change as training goes, as they were when it drove its best run: the band, in `gen000123_24.650s.band.txt`, and the speeds of input 14, in `gen000123_24.650s.speeds.txt`. The show window drives the brain with them (see "The show window"). They are kept and deleted with their brain.

A saved brain is a normal `.brain` file: `--game drive` drives it, and so does `--game show` when you name it, or a new training run can start from it.

### Replays of the best runs

Training saves a track's first finish, and after that each finish faster than the fastest run kept, as it was driven: the steering, gas and brake the car was given at each step, and where it was. The file goes in the track's `replays\` folder, named with the track and the time:

```
== new best on this track, saved to tracks\A01-Race\brains\gen000123_24.650s.brain
   replay: this run is saved as tracks\A01-Race\replays\A01-Race_24.650s.run.txt, as it was driven; the show window plays it back next
```

Writing that file is all a training window does for it, so it costs training nothing. None is deleted.

The show window plays the fastest of them back (see "The show window"). The first time it plays a run, it also has the game save its own replay of it, a `.Replay.Gbx`, with TMInterface's `save_replay` command:

```
show: A01-Race_24.650s.run.txt: FINISHED 24.650s, as it was driven
      replay: the game saved its replay of this run as ...\Documents\TrackMania\Tracks\Replays\A01-Race_24.650s.Replay.Gbx; a copy is tracks\A01-Race\replays\A01-Race_24.650s.Replay.Gbx
```

The game writes the file in its own replay folder, where its replay browser lists it, and the program copies it beside the run file.

For this the show window starts the race for real, as the Delete key does, plays the run back, and saves the replay only if the run finished in the same time. Every other restart, in every window, rewinds to the start, which is quicker. The game's recorder runs on through rewinds: a replay saved in a training window after a day of training was 191 MB, and the window stopped for over ten seconds to write it. Saved from a real start, the replay of a 35.210 s run on B03-Race is 37 KB. If the run comes out differently from a real start, the line says so, and the show window tries again on its next run, three times at most. Training without `--show` saves the run files only; `--game show` makes the game's replays from them later.

Read back with this program's own replay reader, the game's replay of that B03-Race run holds the car's place every 0.1 s for the whole 35.2 s, the same places as the run file, and the four checkpoint times, the last of them the finish at 35.210 s. Its header has no time and no driver's name, because the plugin keeps the game from ending the race at the finish, so that it can rewind. It has not been opened in the game's replay viewer yet.

The fastest run kept is read from the names in the track's `replays\` folder when training starts. A track with none has its next finish saved, whatever the time, and from then on each faster one. So a track whose best time was driven before runs were saved has a run to show again after one finish, though not that best run. Training says which case it is when it starts:

```
replays: none kept yet, so the next finish is saved in tracks\B03-Race\replays as it was driven, and after that each faster one; the show window plays the fastest back and has the game save its own replay of it
```

Saving the game's replay needs TMInterface 2.2.0 or newer. If the file doesn't turn up within three seconds of race time, the line says so, and the game's console (the `~` key) shows what `save_replay` answered.

### Grading along the fastest line

Your recorded line does two jobs. The brains steer by it: every input is measured from it. And runs are graded along it: progress for cars that don't finish, the checkpoint check, and the leash that ends a run once the car is more than 90 m from the line. A car that finishes is graded on its time alone.

With `--follow-best`, the grading moves to the fastest finish so far. When a generation's best finish beats the current grading line's time by 0.3 seconds (`--follow-margin 0.5` changes that), its path becomes the new grading line and is saved to the track's `best_line.txt`. The leash then measures from both lines, so a car is only ended when it is 90 m from each, and a shortcut the brains find is never cut off for leaving your line.

The brains keep steering by your recorded line. Steering by the new line was tried first and failed in testing: every input changed at once, so the best brain no longer knew where it was, and nothing finished again in 50 generations.

Stopping and starting again with `--follow-best` picks up `best_line.txt` where it left off. Delete it to start grading along your recorded line again. Lines recorded with `--game record` also store your lap time, and lines made with `--game route` the replay's; for an older `route.txt` without one, the first finish becomes the grading line straight away.

### Big jumps

Small mutations fine-tune the best brain, and on a long run that is all they do: the whole generation ends up as small variations of one brain, and the time stops moving. A first 645-generation run with the memory inputs sat at 24.68 s from generation 77 on, and the four brains kept each generation all finished within 0.02 s of each other.

So the last quarter of each generation are big jumps. Each one starts from a copy of a kept brain, like the others, but 10% of its weights change instead of 5%, and each by up to an amount picked for that child between 0.3 and 1.0 instead of 0.2. (A typical weight in a trained brain is about 0.5.) Most big jumps drive worse, so they cost a quarter of each generation's runs. They are how training tries a different way through a corner, and how the memory inputs get weights large enough to matter.

The console marks those cars `[big jump]`, adds `from a big jump` to a generation's best when one of them won, and prints a line like this after each generation:

```
   big jumps: 3 of 10 finished, best FINISHED 25.310s
```

If no big jump finishes for hundreds of generations, the jumps are too big to land; lower `BigJumpChance` or `BigJumpMax` in `Game.cs`. If they keep finishing close to the best but never beat it, they may be too small to reach anything new.

### The band

Each track keeps its 10 fastest different lines in `top_lines.txt`. A finish joins them if it is within 5% of the fastest finish driven in training on the track and runs at least 3 m away from every kept line somewhere along the route, or if it beats the kept line it matches, which it then replaces. When a faster finish comes in, lines more than 5% slower than it drop out. A track with no `top_lines.txt` yet starts from its `best_line.txt` and `route.txt`, if they have a time.

The 5% is measured from the brains' own fastest finish, not from the fastest kept line. A track's `route.txt` can be a person's run or a record's replay, far faster than the brains' first finishes. Measured from that, no finish is kept until one comes within 5% of it, and until then the band has no width. On B03-Race, with a 33.49 s run as its route, the first finish came in generation 88 and the band stayed one line until generation 213. Now the first finish makes a band, and the band follows the brains' own lines as they get faster. The route's own line is kept like any other, while it is faster than the brains' best or within 5% of it: on A02-Race your 18.52 s lap is too slow beside the 16.640 s best line, and drops out.

The band is the part of the track those lines use. Every 2 m along your recorded line, it runs from the kept line farthest to one side to the line farthest to the other. With one line it has no width; it widens as different lines come in.

Two of the brain's inputs (19 and 20) are the room the car has to each edge of the band. So the brain can tell where the fast lines run without being held to one of them: the score has no reward for staying inside. After each generation that changes the kept lines, the console prints the band:

```
   new band: 10 lines, 14.080s to 14.180s; widest 16.7 m at 250 m along the route
```

The band changes whenever the kept lines do, and it is among the brain's inputs, so the same brain can drive a little differently after it changes, as after a new speed reference (see "Runs that don't repeat").

### Exploring other lines

The best tenth of each generation are mostly copies and near copies of the best brain, so they all drive its line. A car that tries a different line through a corner is usually slower at first, so it isn't kept, and that line is lost before it can be tuned.

So each generation also keeps one explorer: the best car outside the best tenth that went at least 3 m outside the band somewhere. If the best car finished, only finishers count. Before the track has a band, an explorer is a car whose path strayed 3 m from the best car's path instead. The band is the one from before the generation, so its own finishes don't count against it. The explorer is copied unchanged into the next generation and is one of the brains children are bred from, like the best tenth, though the least likely to be picked. While its line stays different it can be kept again, generation after generation, so mutations get time to make that line fast. If it gets within 5% of the fastest time, it joins the kept lines and widens the band.

After each generation the console says which car was kept, how far outside the band it went, and where:

```
   exploring: car 5 (FINISHED 14.280s) went up to 13.4 m outside the band, at 119 m along the route; kept for breeding
```

`--explorers 2` keeps two, each also at least the gap from the other's path. A bigger `--explore-gap` keeps only cars that took a really different line; a smaller one lets in cars that only cut a corner a little tighter.

### Technique rewards

Some faster ways round a corner are techniques players use on purpose: a speedslide, a drift, a brake tap in a slide. A brain trying one for the first time usually gets it slightly wrong. The slide gains speed, then a bad exit loses it again, so the car finishes no faster, isn't kept, and the technique is lost before its exit can be tuned. Technique rewards keep it alive.

While a car drives, training notes each stretch where it did something that looks like one of these (the speeds come from `tech.md`):

| Technique | What counts |
|---|---|
| Speedslide | Sliding at a small angle (about 1° to 20°) above 378 km/h, without braking |
| Drift | The rear sliding at about 6° to 45°, steering, and braking in the last 0.3 s, above 191 km/h |
| Neoslide | The same below 191 km/h |
| Bugslide | Gas, brake and steering together with the car 45° or more to its travel |
| Autoslide | Full steering and sliding above 598 km/h, without braking |
| Brake tap | A brake press of 0.2 s or less, started while sliding |
| Release | Off the gas and brake while steering, without sliding |
| Wiggle | Three or more hard changes of steering side within 0.6 s while sliding |
| Airbrake | Braking with no wheel on the ground |

When the car finishes, each of those stretches, plus 30 m after it, is timed against the best run so far on the same stretch (`best_speeds.txt`). Overlapping stretches count once. Only stretches where the car was faster pay: the bonus is half the time they gained, and at most 0.1 s a run. It is added to the car's score as if its finish time were that much less. A car that tried a technique and lost time with it gets nothing, and so does a car that was faster without one. Runs that didn't finish get no bonus.

A technique that gains time but costs it back later in the run still scores a little, which is the point: it keeps the brain in the best tenth long enough for its children to learn the exit. To pass a faster car, a car must have lost less than half of what its techniques gained. The generation's best is always the fastest run without bonuses, so the saved brain, the record and the line it is graded along never come from a bonus.

After a generation where some finisher gained time with a technique, the console says which, and how many of the kept brains had one. The dashboard keeps the same for every generation (see "The dashboard"):

```
   techniques: 3 of 31 finishers gained time with them (speedslide 2, brake tap 1); the most 0.021s (speedslide); 2 of the 4 kept
```

Wall hugging is not on the list. It shortens the line by riding along the wall. The game says when the car touches a wall, but a touch that pays looks the same as one that doesn't, so a wallhug counts as a wall hit (see "Punishments"). That punishment is small, and a tighter line still pays through the finish time.

### Punishments

A punishment lowers a run's score for something the car did that cost time and bought nothing. There are two: speed lost for nothing, and hitting a wall. The first is the other side of technique rewards, and it is measured the same way. The second is under "Wall hits" below.

A car loses speed where it brakes, lifts, slides wide or touches a wall. That can pay: braking into a corner sets up a faster way out of it. So a fall in speed is punished only where it didn't pay.

After a finish, training finds each stretch where the car's speed fell by 2 m/s (about 7 km/h) or more, from where the speed was highest to where it was lowest. Each stretch, plus 30 m after it, is timed against the best run so far on the same stretch (`best_speeds.txt`). Overlapping stretches count once. A stretch counts as lost for nothing when both of these hold:

- The car took longer over it than the best run did.
- At the end of it the car was going no faster than the best run was there.

A car that came out of the stretch faster than the best run isn't punished for it, since the speed it gave up may pay yet. A run that beat the best run's time isn't punished at all: whatever it gave up, it finished faster. A hill, a landing or a corner that every car must slow for costs the best run speed too, so it only counts against a car that lost more time there than the best run did.

The punishment is half the time lost, and at most 0.1 s a run. It is taken off the car's score as if its finish time were that much more. The generation's best is always the best run without punishments, so the saved brain, the track's best time and the line it is graded along never change with one. A punishment only changes which of the other cars are kept for breeding.

Only a finish is punished, and only once the track's best run is a finish too, as with technique rewards. Until a track has a finish, the best run is the one that got furthest, and it may have got there at speeds no car can hold to the finish. When unfinished runs were held to it in the sim, the first finish came later (see "What the sim says").

After each generation with a punished car, the console says how many there were, and what the generation's best run lost and where:

```
   punished: 9 of 12 finishers lost speed for nothing, 1.84s each on average; 3 of the 4 kept; the best run lost 2.73s in 7 places, the most from 410 m to 538 m (1.30s)
```

The last part says where the best car is still giving speed away. The numbers above are an example, though its last part is what this measure gives for a 37.14 s run on B03-Race against the 33.68 s best run: of the 3.5 s between them, 2.7 s went in seven falls in speed that bought nothing. The dashboard keeps the same for every generation (see "The dashboard").

In the sim about nine finishes in ten lost some time this way, and more than half lost over 0.2 s, which gets the whole 0.1 s. So what the punishment mostly does is set apart the finishes that lost little or nothing: among cars that finish within 0.1 s of each other, it moves those ahead. `--punish 0` turns it off, and "What the sim says" has how it did in the sim.

#### Wall hits

The game says when the car's body touches a wall, and plugin 1.3 passes that on with every step. A touch counts as a hit once it has lasted 0.1 s, or once the car is 2% slower than it was before the touch. A touch that goes on counts as a hit again every half second, so riding along a wall costs more than bouncing off it once. A touch within 0.2 s of the last one is the same touch.

A touch has to last or cost speed because the game's signal also comes on for a few hundredths of a second with no wall near. On the map this was tested on, every car showed it twice in its first second, in the middle of the road, as it threw its steering from one side to the other. Those touches cost no speed, and they aren't counted.

Each hit takes 0.02 s off the run's score, as if its finish time were that much more. For a run that didn't finish that is 0.6 m of its distance. A run's hits cost at most 0.5 s for each kilometer of the track, and 0.5 s on a track shorter than a kilometer. A hit already costs the car the speed it loses, so the punishment is small. On a 12 km map in the game, the cars of one generation drove 2.7 km to 4 km before they stalled and hit a wall 24 times each on average, which cost each about 15 m. It sets apart cars that got as far, or finished as fast, with fewer hits. Every run is punished for its hits, finished or not: a hit needs no best run to be measured against. As with the other punishment, the generation's best is always the best run without it.

After each generation the console says how many cars hit a wall, and how often and where the best run did:

```
   walls: 17 of 20 cars hit a wall, 6.2 times each on average; 3 of the 4 kept; the best run hit one 3 times, at 410 m, 980 m and 2210 m
```

The places are meters along your line. `--wall-hit 0` turns the punishment off, and `--wall-hit 0.05` makes a hit cost more. A game window still running an older plugin doesn't say when the car touches a wall; the console says so once, and no hits are counted. Wall hits are counted in the game only: the sim has no walls.

### The myth

The track's world record is a line no brain steers by and none is shown whole. A car only glimpses it, in visions that last one second:

- **Earned:** a car that comes within 5 m of the record's line, after being 8 m or more from it, sees it.
- **Sparks:** about one 10 m stretch of the route in eight gives a vision to any car passing through it the first time. They are fixed places, so runs still repeat.

During a vision, three inputs (21 to 23) show it: how clearly the car sees it, where the record's line goes 50 m ahead, and how far off it the car is. Without a vision they are 0.

**The shadow.** A car that stays within 2 m of the record's line for more than a second sees nothing more until it leaves. Following the legend one to one shows you nothing. (The first 2 seconds don't count, since every line starts in the same place.)

**Trust.** Each brain trusts each 100 m of the myth by a number from 0 to 1, and sees a vision only as clearly as it trusts that part. A brain new to the myth starts at 0.5, neither believer nor sceptic. After every run it learns, section by section, against its parent's run:

- It saw a vision in a section and got through it quicker than its parent did: the epiphany paid, and its trust there rises a fifth of the way to 1.
- It spent most of a section in the shadow and was no quicker: it followed the myth to the letter and got nowhere, and its trust there falls by a fifth.

Its children inherit what it learned, and the trust is saved in its `.brain` file. So a lineage keeps the parts of the myth that helped it and stops seeing the parts that held it back. The weights evolve as usual and decide what a brain does with what it sees; a brain that trusts the myth can still ignore it.

After each generation the console sums it up:

```
   myth: 4.7 visions a car, 1% of the time in its shadow; 27 sections believed more, 1 less; the kept brains' trust 0.99 (0.97 to 1.00)
```

Every 20 generations (`--myth-test`), car 1, the best brain of the generation before, also drives with no visions and with the myth shown the whole way:

```
   myth test: last generation's best drove FINISHED 13.980s as usual, FINISHED 13.980s with no visions, FINISHED 13.980s seeing the myth the whole way
```

Three equal times mean it doesn't use the myth; a much slower run with no visions means it leans on it. These two runs aren't bred from. The examples above are from a test on a fake track, early on, before mutation had given the myth's inputs any weight.

The myth needs a world record that matches the track (see "Comparing with the world record"). Without one, or with `--no-myth`, its inputs stay 0.

### Comparing with the world record

A track's folder can also hold the map's world record. To get it:

1. Search for the map on [TMNF-Exchange](https://tmnf.exchange/tracksearch?query=) and open its page.
2. Under the map's offline records, download the first replay (a `.Replay.Gbx` file).
3. If that record is by an FWO (Fastest Way Only) player, take the next one that isn't. FWO players go after the fastest time the map allows, with shortcuts and tricks that take great skill to pull off, so their records are no fair target for a brain learning to drive the map.

Then run:

```powershell
dotnet run -- --game wr "$HOME\Downloads\A01-Race____.Rollin(00'23''78)OMFG.Replay.Gbx"
```

That reads the replay (the map's name, the driver, the time, the checkpoint times, and where the car was every 0.1 seconds), finds or makes the track's folder from the map's name (`tracks\A01-Race\`), and saves three files in it: a copy of the replay, `wr.txt` with the run, and `wr_line.txt` with its path as a racing line in the same format as `route.txt`. It says whether the record starts and finishes where the track's `route.txt` does, and how far the record's path gets from that route (see "Or use someone else's run"), or, if the track has no route yet, gives the commands that record one or make one from a replay. A slower replay for a track that already has a record is turned away; to swap an FWO record for the next one down, delete the track's `wr.txt` first. Wherever this README says the world record, it means the replay you imported.

Training on that track then compares with the record, as long as the record starts within 10 m of the start of the track's `route.txt` and finishes within 30 m of its end. After each generation's best, and after each run in the show window, a line compares the run with the record:

```
   vs WR 23.780s (Rollin ¬ Law): +0.890s   per 250 m: +0.31 +0.02 +0.05 +0.20 +0.08 +0.04 +0.11 +0.03 +0.06   most lost: 0 m to 250 m (+0.31s)
```

The route is cut into 250 m sections along your recorded line, and each number is how much longer the run took over that section than the record did (negative: it was quicker there). They add up to the gap at the finish. A run that didn't finish shows the sections it got through. The numbers above are an example, not a real run.

A record can cut across a part of the route, when the route is someone else's run or the brains' own line. B03-Race's record leaves the route of a 33.49 s run 434 m along it, and joins it again at 638 m. The record's place along the route is followed across a cut like that. Once the record is more than 20 m from the route, the next 400 m of the route are searched for the first place the record comes within 12 m of while heading the route's way, and the comparison carries on from there. Over the cut, the record's place is spread evenly over the time the cut took. A corner that brings the route back near itself runs the other way, and a part of the map the route comes through a second time is more than 400 m on, so neither is taken for a cut.

Before this was followed, everything that compares with the record stopped at the cut: the line above, the dashboard's record speed and gap along the route, and the judge. That was at 434 m of 1,613 m on B03-Race, and at 1,059 m of 3,919 m on D02-Race. On A01-Race, A02-Race and A03-Race the record never leaves the route that far, and nothing changes.

The record's file has no list of where the checkpoints are, only when they were crossed, so `wr_line.txt` places them where the car was at those times.

### The map's blocks

A map is built from blocks on a grid, 32 m across and 8 m high: straights, curves, slopes, platforms, the start, the checkpoints and the finish. The program reads them from the map's own file, and saves them in the track's `blocks.txt`. The dashboard draws them under the track (see "The dashboard"). The rays read the road from them, and they can make the track's line with no run from anyone (see "The rays" and "The line from the map").

They come from any of these, whichever happens first:

- `--game wr` and `--game route` read them from the replay, since a replay carries a whole copy of its map.
- `--game map` reads them from a map file, or from a replay:

  ```powershell
  dotnet run -- --game map "$HOME\Downloads\D02-Race.Challenge.Gbx"
  ```

- A track with a world record but no `blocks.txt` gets them from the record's replay when training starts.

The file gives only the grid cell of each block's lowest corner and which way it faces, so each block's size comes from a table in `Blocks.cs`. The sizes were measured against the world records of A01-Race, A02-Race, A03-Race and D02-Race, then against runs on four harder maps (C03-Acrobatic, C08-Obstacle, D12-Speed and D13-Race), which added the climbing diagonals, the loops and the dirt roads. B03-Race, the ninth map, added a dirt slope two cells long. Long Swirly, a map built in the editor, added a diagonal four cells long and three across, and a fork. C08-Obstacle's diagonals climb a level a cell, so each is a level taller than it is long. Dirt roads are driven a level below where the map puts them, apart from the high ones, and a dirt hill slopes two levels down to the dirt at its foot, so those blocks reach below their own level. A block type that isn't in the table is taken as one cell, and the command lists it, so its size can be added. When the track has a world record, the command also says how much of the record runs over a block at the car's height, and how much of it is on the road modeled on each block (see "The road on each block" below):

```
blocks: D02-Race: 445 blocks, 150 of them drivable: road, dirt, platform, circuit or tube road, saved to ...\tracks\D02-Race\blocks.txt
blocks: the record (...) is over a block at its height for 3547 of its 3772 m (94%), and on the blocks' modeled road for 3538 m (94%; 9 m beside it); 162 m over no block (jumps, grass, or a block bigger than its size here), 63 m above or below the blocks (mostly jumps)
```

The rest is never on a block: jumps, cuts across grass or dirt, and wall rides along the edge of a cell. On the first four maps it came to 82% for A01-Race (its big jump to the finish), 100% for A02-Race and A03-Race, and 94% for D02-Race. On the harder four it came to 100% for C08-Obstacle, 99% for D13-Race, 77% for C03-Acrobatic (its 160 m wall jump), and 85% for D12-Speed: a jump through three checkpoint rings, the open tops of two loops, and a fall off its half-pipe that the player respawned from. B03-Race's record is over a block the whole way. A much lower share on a new map means some block is bigger than the table says.

#### The road on each block

A block is a whole cell or more, but its road isn't. The game keeps each block's shape in its own packed files, which the program can't read, so `Blocks.cs` models the road on each block from its name and checks the model against the runs:

- A straight runs down the middle of its block.
- A curve (the GTCurve blocks, two to five cells, and the one-cell banked corners) is a quarter circle around one corner of its block.
- A diagonal (the GTDiag blocks) is an S-bend that moves the road one or two cells across.
- A fork (YShapedDiag2, two cells long and three across) is two of those S-bends from one stem. The stem is at the middle of one end, and the branches end in the cells either side of the middle at the other.
- Platforms, the circuit's floor and open dirt are surface all over.
- A dirt road is a road like any other where its shape is known. The fenced straights, the checkpoints, the slopes and the pieces that join dirt road to tarmac run straight through their block. The dirt GTCurve blocks are curves. A plain dirt road block is a straight, a road end or a one-cell corner, and the map's flags for the block say which. Dirt road banked along a hill, its diagonals and its junctions are still surface, since no run has shown their shape.

Road counts 12 m each side of its center line. On straights the car's center stays within about 11 m, and the records hold up to 11.7 m inside a curve's center line, with a wheel on the curb. Banked road and the tube count the whole cell, since runs ride 14 to 16 m out on them.

Which way each shape turns was fitted to the runs. All eight curves on the first four maps fit one rule, whatever their size and whichever way they face, and all nine diagonals fit a second rule, with the Mirror ones (and the banked one marked Right) mirrored. C08-Obstacle's climbing diagonals fit the same rule. The four banked corners have only one block each, so each was fitted on its own. C08-Obstacle's four banked GTCurve2 blocks then each turned the way the corner of the same name does (Down or Up, Left or Right). Eleven dirt curves and corners on A02-Race, B03-Race and D13-Race, on low road and high, fit the curves' rule too. Long Swirly has two forks, and its run drives one branch of each, a different one, so both branches are checked: the run is on the modeled road for all of its 6,983 m.

The dirt roads were surface at first, like the dirt around them. B03-Race showed why they can't be: its line cut across the inside of a fenced curve and turned round inside a fenced checkpoint, and cars steering by it kept running into the wall.

The command's check (above) says how much of the record is on the modeled road. On all nine maps the run is on it wherever it is over a block, apart from a few cut corners: 9 m on D02-Race, 8 m on A02-Race, 4 m on D13-Race and 22 m on C08-Obstacle. Turning the curves the wrong way leaves about 250 m of the records of A03-Race and D02-Race beside the modeled road, so a wrong shape shows.

The rays and the line from the map both use these shapes.

#### The line from the map

`MapLine.cs` joins the blocks' roads (see "The road on each block") into one network of roads:

- Each road block is its center line, end to end, and road ends that meet are a junction. A road end runs onto the floor in front of it only where no other road goes on from it.
- A fork is its two branches, joined at the stem, so the stem is an end as well. A car that comes down one branch doesn't turn round the fork's point to go back up the other.
- Platform, circuit and dirt cells join the cells beside them. Dirt and hills off the dirt road cost half as much again a meter, so the line keeps to the dirt road where there is one.
- Dirt with a road standing on it isn't open ground. The road is there with its fences, its curbs or the bank it is built on, so a road across dirt is driven from its ends and never crossed from the side. A road a level or more above the dirt, on pillars, leaves the dirt under it open.
- Walls are ridden. The car gets onto a wall from the floor only at the foot of a quarter-pipe (the curve at the bottom of a loop). From there it rides up and down the walls stacked on it, along the walls beside it, and over the top of a loop, driving upside down. A loop's top can be open for a cell, and the car crosses that gap upside down (D12-Speed has two).
- A gap the map means you to cross is a jump, from a road end or platform edge joined to nothing to another one ahead that faces back toward it. A ramp (a slope block) can launch the car up to three levels. From anything flat the car only carries as far as it falls at top speed (77 m/s), so a jump can't run back up the way a ramp came down. Two road ends on the ground that face each other are a drive across the grass between them.
- A car keeps about 45 m/s through a quarter turn on one cell. D02-Race's record turns onto a platform at 84 m/s and leaves its edge at 47 m/s. So a jump off a platform's side that needs more speed than that is only taken going straight at the edge, not straight after a turn or coming down a wall.
- Off the top of a straight wall, the car can jump along the wall's line to the top of the next wall that faces the same way. C03-Acrobatic's jump is 160 m. A quarter-pipe alone doesn't launch a car along its line: D12-Speed's run falls through the gap in its half-pipe.
- A checkpoint ring in the air is passed by a jump through it, and one that no jump crosses by driving under it, unless the record flies through it (see "Where the record shows the way").

The search starts out the way the start block faces. It takes the checkpoints in the order that makes the line shortest, and never doubles back on the road it just came along: a car can't turn round on a road for free. Checkpoints in a race can be taken in any order. With a record, the line takes them in the record's order. Without one, the search finds the shortest order of up to 12 by keeping the cheapest way through every set of checkpoints, and with more it takes the nearest by road each time. Last, it smooths the corners left by crossing open floor cell by cell.

Its output follows the record check:

```
map line: 3838 m from the start through 4 checkpoints to the finish, with 3 jumps (of 5 the map allows), saved to ...\tracks\D02-Race\map_line.txt
map line: the track's own route.txt is kept; to train from the map's line instead, copy map_line.txt over it
the record's path is at most 27 m from the line, 23.6s into the record, near 1707 m along the line
  within the 90 m a run may stray from the line the whole way
```

How far a good run gets from the map's line:

| Map | The map's line | The run's most from it |
|---|---|---|
| A01-Race | 2,152 m | 51 m, across the open circuit floor |
| A02-Race | 847 m | 43 m, across the dirt arena |
| A03-Race | 1,464 m | 11 m |
| B03-Race | 1,590 m | 20 m |
| D02-Race | 3,838 m | 27 m, with the same three jumps |
| C03-Acrobatic | 749 m | 17 m, with the same wall jump |
| C08-Obstacle | 2,313 m | 13 m, up and down its climbing diagonals |
| D12-Speed | 4,243 m | 51 m, through both loops and three checkpoint rings |
| D13-Race | 4,057 m | 28 m, with the run as its guide in two places |
| Long Test | 12,343 m | 12 m |
| Long Swirly | 7,077 m | 12 m, through both forks |

A run that stays within 90 m of the line the whole way is one a car steering by it can drive. The runs on the four harder maps aren't world records, and D12-Speed's falls off once and respawns, but each stays inside that 90 m. Long Test and Long Swirly were built in the editor, and their runs are their builder's.

#### Where the record shows the way

The blocks can't always say which way the line goes. Where they can't, the track's record shows the way, for that stretch and no further. Any run imported with `--game wr` is the record here. There are four cases:

- **The order of the checkpoints.** A map leaves the order open, and the blocks only say which order is shortest. The line takes the checkpoints in the record's order.
- **A ring the record flies through.** From the blocks alone, a ring that no modeled jump crosses is passed by driving under it. If the record is falling as it passes the ring, its jump is the way through instead, from the last road or floor it was on before the ring to the first it comes down on. The line takes the jump only going straight at it, since it needs the record's speed.
- **A leg the blocks don't join.** If the blocks give no way from one checkpoint to the next, that leg is the record's path.
- **A stretch where the line goes wrong.** Each leg of the line is walked beside the record's same leg. Where the two part, the line usually keeps its own way: on open floor the map's shortest way and a fast car's differ, and that is for training to settle. There are two exceptions. One is where the line doubles back: it turns round and drives back along a road it has already driven, where the record went on. The other is where the record gets more than 75 m from the line. A run ends at 90 m from its line, so no run steering by this line could take the record's way there. In both, the line takes the record's path from where the two part to where they meet again.

The program tells a jump from a hill by how the record's height changes. In the air the car falls at 25 m/s², and on road or floor, hills included, the change stays near nothing.

The record is the guide only if its checkpoints pair off with the map's, one to one. The command says what it used:

```
map line: 4057 m from the start through 8 checkpoints to the finish, with 1 jump (of 1 the map allows); the record shows the way for its jump through the checkpoint ring at cell 21, 3, 16, and for 426 m on the way to checkpoint 6, where the map's line left it further off than a run may stray, saved to ...\tracks\D13-Race\map_line.txt
```

D13-Race is the only one of the nine maps where the record changes the line, and it does so twice. Its last checkpoint is a ring that the run jumps through off a ramp, 25 m above the dirt. From the blocks alone the line drives under it. And between its fifth and sixth checkpoints the shortest way crosses open dirt in a straight line, where the run swings 99 m wide of that at about 80 m/s. From the blocks alone the line is 3,603 m. With the run's jump and 426 m of its path it is 4,057 m, against the run's 4,039 m, and the run stays within 28 m of it. The other eight lines come out the same with a record as without one.

Importing a record after the line was made doesn't change the track's `route.txt`. `--game wr` writes `map_line.txt` again and leaves the track's own line alone, so copy `map_line.txt` over `route.txt` to train from the new one.

The line is flat, like every route here: x and z, no height. Through a loop it runs back over itself in top view, and up a wall it says where to go along the wall but not how high. No net has trained on the four harder maps yet.

#### The rays

Inputs 24 to 28 (see "How the brain works") are five rays from the car: 60° and 25° to its left, straight ahead, and 25° and 60° to its right. Each reads how far the car could go that way before leaving the road, up to 100 m, testing a point every 2 m.

In the game the road is the blocks' modeled road at about the car's height: the blocks at its level, the level below, and the level above, for a slope rising ahead. Grass, a jump's gap and the ground beside a road are off it. A road block's road is about 12 m each side of its center line, so on a road with borders a side ray ends about where the border is. Floor blocks (platforms, the circuit, dirt, the glass road) count as road across the whole cell, with one exception. Open dirt doesn't count in a cell where a tarmac road stands on it: the dirt there is behind the road's border, so only the road is road. The glass road joins itself in straights and corners a level above the road beside it; which of those a cell is isn't read yet, so its whole cell is floor. Walls and loops are floor blocks in the model, so a ray doesn't stop at a wall: it can't tell a wall from more floor. In the sim the road is the track's band, tested every 4 m. A car off the road reads 0 on every ray, and so does a track with no `blocks.txt`.

Along the first four maps' records, the ray straight ahead averages 63 to 89 m. The 60° rays average 9 m and 20 m on A03-Race's narrow road, and 79 m and 74 m on A02-Race, with its dirt arena.

A map built in the editor can have dirt under every cell, and Long Swirly does: 961 blocks of it under 81 of road. While that dirt counted, the ray ahead and the two rays to one side read the full 100 m on every sample of its record, and the two to the other side on 93% and 83%. The rays said nothing about where the road went. With the dirt under the road left out, the 60° rays read 10 m and 16 m at the middle sample, the 25° rays 24 m and 32 m, and the ray ahead 60 m. The same rule moved the rays on 31 of the 150 samples of A02-Race's record and 17 of B03-Race's 241, where tarmac meets dirt. Over the whole record that shortens a ray by 5 m on average on A02-Race and 3 m on B03-Race. A01-Race, A03-Race, D02-Race and Long Test have no dirt, and their rays are the same on every sample. A brain trained on one of those three maps before this saw the old readings. Dirt under a dirt road still counts, since both records drive the dirt beside a dirt road in the road's own cell (see `FUTURE.md`). The five rays take under 0.2 ms a car in the game. In the sim they make each car's step about half again slower (10.5 µs to 15.3 µs).

### The leaderboard

Training also says what place the track's best time would take on the map's leaderboard on [TMNF-Exchange](https://tmnf.exchange/), where each player's best replay counts once. The dashboard has it as the "Leaderboard place" tile, in its own leaderboard section (see "The dashboard"), and as the Place column of the generations table; hovering over the time chart gives the place of the best so far. The console prints it when training starts, and with each new best:

```
   leaderboard: 16.150s would be 960th of 1,747 on TMNF-Exchange (https://tmnf.exchange/trackshow/2236); 959th is 16.140s by <player>
```

Each track has its own leaderboard, in its own folder (`leaderboard.txt`), so A01-Race's times are never placed on A02-Race's. Training finds the map on the site by the map's id, read from the world record's replay in the track's folder, which names exactly one map; that is one more reason to import the record with `--game wr`. Without a record it looks for a track of exactly the map's name, and uses it only if there is just one. The console says which track it found and links its page:

```
leaderboard: A02-Race is A02-Race on TMNF-Exchange (found by its map id, from the record's replay): https://tmnf.exchange/trackshow/2236
```

A saved leaderboard whose map id isn't the track's (say, a record of another map imported into the folder since) is thrown away and the map looked up again. To point a track at another of the site's tracks, put the number from the address of its page in the first line of `leaderboard.txt` as `track <number>`, and delete the `uid` line.

The leaderboard is read in the background, so training doesn't wait for it, and read again when the saved one is more than 12 hours old. Without an internet connection, training goes on with the saved one, or without a place. `--no-leaderboard` turns it off.

The place is where the track's best time would land, not a run that was uploaded: a brain's run doesn't go on the site, and the game's own online rankings are separate.

### Runs that don't repeat

The game is meant to be deterministic: the same brain from the same start should drive the same run every time, to the thousandth of a second. Training relies on that. The best brain of each generation is copied unchanged into the next, as car 1, so its time can only be beaten, never lost to luck.

A 216-generation run on A01-Race at speed 50 broke this. Car 1 repeated the previous generation's best time only 28 times. The rest came out up to 0.2 s slower, and some stalled. The best time stayed at the 24.700 s of the first generation, so no brain was saved after the first, because a brain is saved only when it beats the track's best. The next run, at speed 10, repeated every time from its third generation on, and saved a new best of 24.680 s in its eleventh.

Speed also changes the run itself. The show window, at speed 1, drove the brain saved at 24.700 s in 24.66 to 24.67 s. A time is only comparable with times driven at the same speed, and the show window's times can differ a little from training's. A plugin reload (when the plugin file changes, or a window restarts) changes one run too. The first run after it starts the race for real, and there the brain's first step comes at 0 ms of race time, where a rewound run's first step comes at 20 ms. Expect one `repeat:` line after it.

The game itself does repeat. A run played back, with the steering, gas and brake it was driven with, came out the same every time it was tried: a 35.210 s run on B03-Race, driven at speed 10 in one window, finished in 35.210 s in another window at speed 1, 22 times out of 22 (see "The show window"). So what doesn't always repeat is a brain reading its inputs again, and the show window plays runs back instead.

The numbers a brain reads have to repeat too. The speeds of input 14 used to be saved to three decimals, and a brain's trust in the myth to four, while training drove with the whole numbers. So the show window gave a saved brain inputs that differed from training's in the last decimals. On B03-Race, a brain that finished in 44.160 s in training stalled a third of the way round in every run in the show window, and this is the one difference found between the two. Both are now saved whole, as the band already was. The next new best on B03-Race will show whether that was all of it. Brains saved before the change keep their rounded files.

Training now checks this every generation. When car 1 doesn't repeat the best run of the generation before, it prints:

```
   repeat: last generation's best drove FINISHED 24.880s this time, against FINISHED 24.720s then (28 of 216 repeats matched this run)
```

It skips the check after the speed reference (input 14) or the band (inputs 19 and 20) changes, or after car 1's trust in the myth changed, since then the brain rightly drives differently. To find the fastest speed that repeats, open one window and drive one brain at a speed, watching whether every run gives the same time:

```powershell
dotnet run -- --game drive A01-Race --speed 50 --no-draw
```

Then try 25, then 10. Use the highest speed at which every run repeats.

### How much of the search space has been tried

After each generation's best, a second line shows how far the search has got:

```
   searched: 1,240 networks tried of 10^20,065 possible (1 in 10^20,062)  [28-32-32-3: 2,083 weights and biases]
```

- **Possible** counts every setting the network's numbers could hold. Each weight and bias is a 32-bit number, so it has 2^32 (about 4.3 billion) possible values, and a network with 2,083 of them has (2^32)^2,083 settings, about 10^20,065. A few of those values mean the same number or aren't numbers at all, which barely moves an exponent that size.
- **Tried** counts the different networks that have driven a run. Elites copied unchanged into the next generation are the same network, so they count once. The count is kept in `tried.txt`, so it adds up across runs; the brain a new run starts from is counted again, so it gains one per restart.
- Both come from the network the training uses. Change its size (`BrainShape` in `Evolution.cs`) and the possible count changes with it, and the tried count starts again from 0.

Evolution doesn't search that space evenly. Each child is a small change to one of the best brains, so it explores close to what already works.

## The sim

### Watch it learn

```powershell
dotnet run
```

Opens a window on random track 2. The gold car is the one furthest along, and the yellow dots are the points on the racing line it is looking at.

```powershell
dotnet run -- 7
```

Opens a window on random track 7. Any whole number picks a different random track.

```powershell
dotnet run -- A01-Race
```

Opens a window on a game track, built from the route recorded for it in `tracks\A01-Race\` (see "Your first track, step by step"). The road is 20 m wide unless you give a width in meters after the name, as in `dotnet run -- A01-Race 25`.

Keys in the window:

| Key | What it does |
|---|---|
| Space | Fast-forward on or off |
| N | Switch to a new random track |
| M | Mix: a new random track every generation, so brains learn to drive any track |
| S | Save the best brain so far to `best.brain` |
| L | Load `best.brain` and start a new population from it |
| R | Restart from random brains |

### Train without a window

```powershell
dotnet run -- --headless 150 A01-Race
```

`--headless <generations> <track>` runs the sim as fast as the computer allows and prints one line per generation. At the end it saves the best brain to `best.brain`. The track can be:

- a number, for a random track (`--headless 100 3`)
- `mix`, for a new random track every generation (`--headless 300 mix`)
- a game track's name, for a track in `tracks\` (`--headless 150 A01-Race`), or the path of a route file, with an optional road width after it

On a 2 km track, 200 generations take about two and a half minutes.

Four options go anywhere after `--headless`:

- `--mutation judged` turns the judge on, and `--mutation plain` turns sized mutation off (`sized` unless you say; see "Sized mutation" and "The judge"). In the sim the judge compares runs with the best run so far, since the sim has no world record.
- `--taught 3` has the gains net teach three children of each generation (see "The gains net"). It reads `gains.brain` from the folder the command is run in, if there is one, and saves it there at the end.
- `--punish 0.5` turns on the punishment for speed lost for nothing, which the sim leaves off unless you say (see "Punishments").
- `--seed 7` starts the random numbers from 7, so the same command gives the same run again.

### Test a brain on tracks it has never seen

```powershell
dotnet run -- --test best.brain
```

Drives the brain alone on random tracks 1000 to 1019 and reports which it finished and how fast. This is the check for whether a brain learned to drive in general or only learned one track.

## How the brain works

The network is 28 inputs, two hidden layers of 32 nodes each (ReLU), and 3 outputs: 2,083 weights and biases in all.

The first 9 inputs describe the car at this moment, measured from the racing line:

1. to 5. The direction to points on the line 10, 25, 50, 80 and 120 m ahead, from -1 (far left) through 0 (straight ahead) to +1 (far right).
6. How far the line is to the car's left or right, in units of 10 m.
7. Speed, in units of 100 m/s.
8. How much the front wheels are sliding, from 0 (gripping) to 1 (sliding hard). The game reports each wheel as sliding or not, so this is 0, 0.5 or 1.
9. How much the rear wheels are sliding, on the same scale. Front sliding is understeer and rear sliding is a drift.

The network has no memory of its own: it sees one moment and answers. The next 6 inputs carry the run so far into that moment, so it can tell whether what it did earlier is paying off:

10. to 13. Speed now minus speed 1, 2, 4 and 8 seconds ago, in units of 50 m/s, from -1 (slower now) to +1 (faster now). Before the start counts as standing still.
14. Speed now minus the best run's speed at this point on the line, on the same scale. Positive means ahead of the best run's pace here.
15. Seconds since the brake was last on, divided by 5, so 0 means braking now and 1 means at least 5 seconds ago (or never).

Input 15 is how it can learn whether braking pays: a car that braked 2 seconds ago and is faster now than it was 2 seconds ago sees both at once. A network takes a fixed number of inputs, so it can't be handed a list of every time it braked; the time since the last brake, read beside the four speed changes, carries the part that matters.

The best run for input 14 is the fastest finish so far. Before anything finishes, it's the run that got furthest. In the game it is saved to the track's `best_speeds.txt` (one speed every 2 m along your line), so it carries over when you stop and start again. In the sim it lives only as long as the window, and on mixed tracks it is off (0), since every track is different.

The next 3 inputs describe the car's body, for techniques that depend on how the car moves rather than where it is (see `tech.md`):

16. The slide angle: the car's sideways speed divided by its speed, from -1 (moving sideways to the left) through 0 (moving where it points) to +1 (sideways to the right). Inputs 8 and 9 say whether the wheels slide; this says how far round the car has turned against its travel, which a drift, a speedslide or a bugslide needs.
17. The share of wheels touching the ground, from 0 (in the air) to 1 (all four). The plugin reads each wheel's ground contact from TMInterface. In the sim the car never leaves the ground, so it is always 1.
18. Vertical speed, in units of 20 m/s, from -1 (falling fast) to +1 (rising fast). Always 0 in the sim.

The next 2 inputs place the car in the band (see "The band"):

19. The room to the band's right edge, in units of 10 m, from -3 to +3: positive while the edge is still to the car's right, negative once the car is past it.
20. The room to the band's left edge, the same way.

Right and left are the car's for a car pointing along the route. Both are 0 in the sim, and in the game until the track has a kept line.

The next 3 are the myth's (see "The myth"), 0 except during a vision, and always 0 in the sim:

21. How clearly the car sees the vision: its trust in that part of the myth.
22. The direction to the record's line 50 m ahead, from -1 (far left) to +1 (far right), times that trust.
23. How far the record's line is to the car's left or right, in units of 10 m, times that trust.

The last 5 are the rays (see "The rays"), in the game and the sim alike:

24. to 28. How far the road goes from the car at 60° left, 25° left, straight ahead, 25° right and 60° right, in units of 100 m, from 0 (no road that way, or the car is off it) to 1 (100 m or more). In the game they read 0 on a track with no `blocks.txt`.

New random brains start with zero weights on inputs 10 to 28. With random weights there, the memory inputs drowned out the steering and slowed learning in the sim, so they start unused and mutation brings them in. The body inputs start the same way; in a sim test, 6 of 8 runs had a finished lap by generation 60 with them, against 3 of 8 without.

Outputs:

- Output 1: gas above 0, brake below -0.5. On this output gas and brake can't be on together.
- Output 2: steering, from -1 (full left) to +1 (full right). TMInterface passes it to the game as analog steering, the way a gamepad stick steers.
- Output 3: brake above 0, whatever output 1 says, so the brain can hold gas and brake together, as a bugslide or a brake tap with the throttle open needs.

Output 3 starts switched off: zero weights and a bias of -0.5, so it reads -0.5 and never brakes until mutation gives it weight. That way new brains and widened old ones drive as they did with 2 outputs.

Scoring (the "fitness" that decides which brains survive):

- A finish is worth the whole track plus a bonus for every second under the time limit, so any finish beats any non-finish, and faster finishes win.
- A run that doesn't finish is worth the distance it covered along the line. In the game, distance past a checkpoint the car hasn't passed doesn't count.
- Ties go to the car that got there sooner. This is worth only 0.1 m per second, so it decides between cars that got about as far, such as the ones that reach the end of the line but are too slow to make the finish.
- In the game, a finish where a driving technique gained time on the best run gets a small bonus (see "Technique rewards").

Breeding: the best brains of each generation are copied unchanged (5 of 50 in the sim, 4 of 20 in the game). Every other slot gets a copy of one of them, picked with a bias toward the better ones, and each weight and bias then has a 5% chance of being nudged by a random amount. That is about 104 changes per child; a higher rate scrambles a network this size faster than evolution can sort the results. Each nudge is sized by how much its weight matters to the driving (see "Sized mutation"). The game also breeds big jumps, which change more weights by more and aren't sized (see "Big jumps").

The sim's car has tires that can slide. Each axle can only push sideways so hard; ask the front for more and the car runs wide, ask the rear for more and the tail steps out. Braking moves weight forward, which gives the front more grip and the rear less, so braking into a corner can start a drift. Steering turns the wheels less at speed.

## Backpropagation

Evolution is still how the drivers learn. Backpropagation was added to the network for three helpers that work beside it: sized mutation, the judge and the gains net. Sized mutation is on unless you turn it off. The judge and the gains net are off unless you ask for them. "What the sim says" below has how each one did.

### The backward pass

The forward pass turns a network's inputs into its outputs. The backward pass, `NN.Backward`, goes the other way. It starts from an output and works out how much that output would change if each weight changed a little. That number is the weight's slope. A node is the sum of its weights times its inputs, plus its bias, so a weight's slope is its node's slope times the input it multiplies. The slopes are worked back from the last layer to the first, each layer handing the one before it the slopes of its inputs.

`NN.Learn` is one step of learning from the slopes: it moves every weight a little in the direction that brings the outputs closer to a target. `NN.LearnPart` is the same step, sized by how far it moves the outputs (a tenth of the way to the target, say), so it can't overshoot.

To check both:

```powershell
dotnet run -- --backprop-test
```

```
slopes: 31245 checked against measured ones, 0 differ by more than 0.1% (the largest difference is 0.000002)
learning: a network copies another one's outputs. Its error on 500 inputs it never trains on:
  before any step   4.0749
  after   1000 steps 1.0823
  after  10000 steps 0.5295
  after  40000 steps 0.3348
```

The first line compares every slope with one measured the slow way: nudge that one weight up and down, run the network again, and see how far the output moved. The rest is a network learning by backpropagation alone, with no evolution.

### Sized mutation

Plain mutation nudges every weight it picks by the same amount. But weights don't matter equally. A nudge to one barely changes the driving, and the same nudge to another turns the car into a wall. So most of a generation's children drive almost like their parent, and a few drive nothing like it.

Sized mutation sizes each weight's nudge by how much that weight matters. After a kept brain's run, the backward pass is run over the moments of that run (every fourth one), and gives how much each output moved with each weight at each moment. The typical size of that is the weight's pull. A weight with more pull than most gets a smaller nudge, and one with less gets a bigger one, between a tenth of the plain nudge and four times it. The sizes are set so that the children change as much in all as plain mutation's would. The same amount of change is spread evenly over the weights, where plain mutation lets it ride on a few.

A weight with no pull at all keeps the plain nudge: its node never fired on that run, or its input was always 0, so there is nothing to size it by. Big jumps stay plain.

Children are mutated this way unless you say `--mutation plain`.

The idea is from the paper [Safe Mutations for Deep and Recurrent Neural Networks through Output Gradients](https://arxiv.org/abs/1712.06563) (Lehman, Chen, Clune and Stanley, 2018). `Sizing.cs` is written from the paper's idea, not from its code.

### The judge

The judge isn't a network and it doesn't drive. It looks back over a kept brain's run and says, for each moment, whether the driving from there cost time. It takes how long the car took over the next 50 m of line, and compares it with how long a faster run took over the same 50 m. That faster run is the world record when the track has one, and otherwise the best run so far.

Time over a stretch of line covers both things a moment can get wrong. A car that is slower than the record takes longer over the stretch. So does a car that is as fast but further from the line, since it drives a longer way round.

The judge then marks the quarter of the run's moments that lost the most. If the run ended short of the finish, the moments in its last 50 m are marked first: whatever the brain did there ended the run.

`--mutation judged` runs both: it is sized mutation, with the judge's marks read into it. A marked moment counts for a tenth as much when the pulls are worked out. So the weights that were working at the marked moments have less pull and get bigger nudges, and the weights that were working where the run went well get smaller ones. Mutation is aimed at the driving that lost time, and is kept away from the driving that didn't.

### The gains net

The gains net is a second network, and it doesn't drive either. It watches every run of every driver and learns, by backpropagation, what makes a car gain speed. For a moment of a run, it is given what the driver saw (the same 28 inputs) and what it did (steering, gas, brake), and it learns how much faster the car went along the line over the next two seconds than it was going at that moment. A crash or a stall counts as speed lost, since the car covers no more line after it.

What a driver sees is the same on every track, so one gains net serves them all. It is one file, `gains.brain`, beside the `tracks` folder. Every run on every map adds to it, and every map's training reads it. The sim keeps its own, in the folder it is run from: the sim's car isn't the game's car, so their gains aren't the same.

It is used to teach. For each moment of a kept brain's run, the gains net is asked whether another action there would have gained more than what the driver did: steering a little more to either side, or the gas or the brake the other way. Where it says so by a clear margin (2.5 m/s), that is a lesson. With `--taught 3`, three children of each generation are taught instead of mutated. A taught child is a copy of a kept brain that takes about half of its run's eight biggest lessons, each one a small step of backpropagation toward the action the gains net prefers.

Evolution then grades a taught child like any other, by how it drives. A wrong lesson costs one car one run.

In the sim the lessons haven't held up yet, so teaching is off unless you ask for it.

### What the sim says

Each helper was tried in the sim against plain mutation. A comparison starts both from the same first generation on the same track (`--seed`) and runs 120 generations. There were six tracks: random tracks 2 to 6, and A01-Race's line driven by the sim's car. Track 2 had 8 seeds and the others 6, so each kind of mutation had 38 runs.

Any of these runs can be had again from its command: `dotnet run -- --headless 120 2 --mutation sized --seed 1` is sized mutation on track 2 with seed 1, and `--mutation plain` gives the plain one. Like every `--headless` run, it saves over `best.brain` in the folder it is run from.

This is the best lap so far at generation 120, as the median over a track's seeds. The number in brackets is how many of those seeds were ahead of plain mutation:

| Track | Seeds | Plain | Sized | Judged |
|---|---|---|---|---|
| Random track 2 | 8 | 11.93 s | 11.30 s (6) | 11.62 s (4) |
| Random track 3 | 6 | 10.62 s | 10.43 s (4) | 10.47 s (5) |
| Random track 4 | 6 | 12.77 s | 11.94 s (4) | 11.77 s (6) |
| Random track 5 | 6 | 10.89 s | 10.68 s (3) | 10.88 s (4) |
| Random track 6 | 6 | 13.27 s | 12.56 s (4) | 12.88 s (6) |
| A01-Race | 6 | 34.78 s | 34.62 s (4) | 34.62 s (5) |

And all 38 runs together, as runs ahead and runs behind. A run with no finish yet is behind one that has finished:

| Generation | Sized against plain | Judged against plain | Judged against sized | Runs with no finish yet (plain, sized, judged) |
|---|---|---|---|---|
| 30 | 22 ahead, 13 behind | 28 ahead, 7 behind | 20 ahead, 15 behind | 9, 7, 3 |
| 60 | 24 ahead, 12 behind | 28 ahead, 8 behind | 19 ahead, 18 behind | 8, 3, 2 |
| 120 | 25 ahead, 13 behind | 30 ahead, 8 behind | 18 ahead, 19 behind | 2, 0, 1 |

**Sized mutation helps.** It was ahead of plain mutation on about two runs in three, by about 1% of the lap time where both had finished. The plainer gain is in runs that get stuck. At generation 60, plain mutation still had no finish on 8 of its 38 runs, and sized mutation on 3. On track 2, two of plain mutation's runs took 88 and 90 generations to reach the finish, and sized mutation's slowest took 19. It doesn't help everywhere: on track 5 the two were level. On these results it was made the default.

The gain doesn't come from changing the weights more, or less, in all. On track 2, plain mutation with half its amount and with double were both slower than plain mutation as it is: 13.49 s and 12.23 s against 12.04 s at generation 120, over 6 seeds. Sized mutation had 11.46 s on the same seeds.

**The judge does as well as sized mutation, and no better.** It was ahead of plain mutation on 30 runs of 38. Against sized mutation it was ahead on 18 and behind on 19, with the same median lap. So the marks add nothing the sim can show to what sizing already gives. Two more tries on track 2 said the same: judging over 150 m in place of 50 m, and judging against a faster run from a longer training, as a stand-in for a record. The sim has no world record, so the judge hasn't been tried on what it was made for.

**The gains net learns its map.** Before it studies a moment, its answer for that moment is scored against what happened, where 1 is a perfect answer and 0 is no better than always answering the average. After 20 generations on a track it scores about 0.8. A gains net that had studied three other tracks first scored 0.87 in its second generation on a new track, where a new one scored 0.69. So what it learns on one track carries to the next.

**Its lessons don't hold up.** The sim can drive a run again exactly, so a lesson can be tried. The best car's run was driven again with the lesson's action forced for a fifth of a second at the lesson's moment, and the rest left to the brain. Over about 1,500 lessons, the gains net expected 8 to 9 m/s more from them. Forced, they lost speed on average. The run as a whole went better about as often as it did with a random other action forced at the same moment: 19% of the time against 26% with a new gains net, and 26% against 25% with the one that had studied three other tracks.

The gains net only sees what drivers chose to do. A driver that brakes is often already in trouble, and one that holds the gas is often on a straight. So it learns what tends to follow an action, which can be far from what the action causes. A lesson is also the action it expects the most from out of eleven, and that favours its biggest mistakes.

**So teaching doesn't pay yet.** On track 2, over 8 seeds, with plain mutation for the children that weren't taught:

| Children taught | Generation 60 | Generation 120 | Seeds ahead of plain at 120 |
|---|---|---|---|
| None (plain mutation) | 13.44 s | 11.93 s | |
| 3 | 12.35 s | 11.71 s | 5 |
| 10 | 15.02 s | 12.82 s | 2 |
| 10, by a gains net that had studied three other tracks | no finish on half the seeds | 14.87 s | 1 |
| 10, mutated as well after their lessons | 12.54 s | 11.98 s | 5 |

Three taught children made no difference that 8 seeds can show. Ten slowed training down, and more so with the better-trained gains net. A taught child did beat its parent more often than a mutated one (5 or 6 times in 100 against 1 or 2), since a small lesson changes a brain less than a mutation does. But it beat it by less, and ten near-copies of the best brains are ten cars that try nothing new. Mutating the taught children as well (`AlsoMutateChance` and `AlsoMutateAmount` in `Gains.cs`) brought training back level with plain mutation.

**The punishment makes no difference the sim can show.** It was run with sized mutation (`--punish 0.5`, which the sim leaves off otherwise) on the same 38 runs and on 8 more: seeds 7 to 10 on tracks 4 and 6, where the first finish comes latest. At generation 120 it was ahead of no punishment on 20 of the 46 runs and behind on 22, and where both had finished, the median difference in lap time was 0.00 s. Up to a track's first finish the two are the same run, since nothing is punished before then.

That is the second version. The first punished every run, finished or not, against the best run so far. Its laps were level too: ahead on 24 of the 46 runs and behind on 20. But its first finish came later than without it on 19 runs and earlier on 7, and at generation 120 four of its runs had no finish, against one. With up to 1 s in place of 0.1 s it did the same over the 38 runs: ahead on 18 and behind on 17, with the first finish later on 16 and earlier on 8. So a run that didn't finish is no longer punished, and the most a punishment is worth stays at 0.1 s.

None of this has been run in the game. There the three options and the punishment have only been checked against a stand-in for the game, to see that training runs with them. What could make the lessons hold up is in `FUTURE.md`.

## How the program talks to the game

`TrackmaniaNN.as` runs inside TMInterface in each game window. It listens on `127.0.0.1` at the port in the TMInterface variable `tmnn_port`, which `--game launch` sets for each window. Every 20 ms of race time it sends the car's state: race time, checkpoints, whether it finished, which wheels are sliding and which touch the ground, whether the body has touched a wall since the last message (plugin 1.3), position, velocity and the rotation matrix. Then it waits for the answer: inputs (steering, gas, brake), a restart (a rewind to the start), a real start of the race (for the game's replay; see "Replays of the best runs"), or a pass (in `--game record`, a pass leaves the driving to you). The full message layout is at the top of `TrackmaniaNN.as`.

## Files

| File | What it is |
|---|---|
| `NN.cs` | The neural network (layers, forward pass, mutation, copying), its backward pass and learning step, and its `.brain` files |
| `Evolution.cs` | The sim's generations: run 50 cars, keep the best, breed the next generation |
| `Car.cs` | A car in the sim: sensing, driving physics, scoring |
| `Track.cs` | Sim tracks: random loops, or a game track from its route |
| `Tracks.cs` | Where each map's files are kept, and which track and brain a command uses when none is named |
| `Route.cs` | The racing line, and `Sensors`, which turns a car's position, its memory, its body, the band, the myth and the rays into the 28 inputs |
| `Myth.cs` | The myth: visions of the world record's line, its shadow, and each brain's trust in it |
| `Band.cs` | The track's fastest different lines (`top_lines.txt`), the band they make, and how far a car is from its edges |
| `Memory.cs` | A run's memory (its speed over time, when it last braked, and what the brain saw and answered at each step) and the best run's speed along the line |
| `Sizing.cs` | Sized mutation: sizes each weight's nudge by how much the weight moves the driving, from the backward pass over a run |
| `Judge.cs` | The judge: where a run lost time against a faster one, and the moments it marks for mutation |
| `Gains.cs` | The gains net: learns from every run what makes a car gain speed, finds lessons in a run, and teaches them to children |
| `Game.cs` | The game: launching windows, the connection to the plugin, recording, training, driving |
| `Playback.cs` | A run as it was driven: what the car was given at each step, saved for the show window to play back |
| `TrackmaniaNN.as` | The TMInterface plugin that runs inside each game window |
| `Gbx.cs` | Reads a TrackMania Nations Forever replay file: driver, time, checkpoint times and the car's path |
| `Blocks.cs` | `--game map`: reads a map's blocks from its map file or a replay of it into the track's `blocks.txt`, with each block's size and the road on it, and checks them against the record; casts the rays over the blocks |
| `MapLine.cs` | The line made from the map's blocks: their roads joined from the start through every checkpoint to the finish, with the track's record as a guide where the blocks can't say (see "The line from the map") |
| `WorldRecord.cs` | `--game wr`: puts a record in its track's folder, finds it for training, and compares runs with it. `--game route`: makes a track's `route.txt` from a replay |
| `History.cs` | Saves each new best brain to the track's folder, keeps 12 of them, and counts the track's generations |
| `Search.cs` | Counts the networks tried against the networks possible, for the line after each generation |
| `Dashboard.cs` | Serves the dashboard page during training, and keeps each track's `stats.jsonl` |
| `Technique.cs` | Technique rewards: notes the stretches where a car used a driving technique, and times them against the best run |
| `Punish.cs` | Punishments: finds the stretches where a car's speed fell, and times them against the best run; counts a run's wall hits |
| `Leaderboard.cs` | Reads the map's leaderboard from TMNF-Exchange into its track's `leaderboard.txt`, and gives a time's place on it |
| `dashboard.html` | The dashboard page: its charts, map and table |
| `Program.cs` | Command-line options and the sim window |
| `TrackmaniaNN.csproj` | The .NET project file |
| `tech.md` | The TMNF driving techniques and bugs, and which of them the brain has the controls and inputs to learn |
| `FUTURE.md` | Ideas not built yet: ranking brains across maps, the dip after a new best, the judge against a real record, lessons that hold up, rays that see a dirt road's fences, a replay the game ends itself, rounder lines across open floor, a map that loads frozen |
| `axes.txt` | Which way is forward and right in the game's coordinates, measured after the first recording (or by `--game calibrate`); shared by every map |
| `tried.txt` | The network shape and how many different networks of it have driven a run, on any map |
| `best.brain` | The best brain from the sim |
| `gains.brain` | The gains net, once `--taught` has been used: one for every map |
| `tracks\` | One folder per map; see below |
| `apex\` | Apex, the second driver, with its own README and files |

A track's folder, such as `tracks\A01-Race\`:

| File | What it is |
|---|---|
| `route.txt` | Your recorded racing line, or one made from a replay with `--game route`: one `x z` point per line, then one `cp <distance>` line per checkpoint and a `time <seconds>` line with the lap time. The brains steer by it. |
| `best_line.txt` | With `--follow-best`: the fastest finish so far, in the same format, used for grading |
| `best_speeds.txt` | The best run's speed every 2 m along `route.txt`, for input 14, with the route length and its time |
| `top_lines.txt` | The fastest different lines, which make the band: for each, a `line <seconds>` line and then its `x z` points, 2 m apart |
| `stats.jsonl` | One line per generation for the dashboard: its times, finishes, explorers and band |
| `leaderboard.txt` | The map's leaderboard on TMNF-Exchange: a `track` line with the site's number for it and its name, a `uid` line with the map's id, a `fetched` line, then one `<milliseconds> <player>` line per player, fastest first |
| `game_best.brain` | The best brain of the latest generation trained on this map, with the band and speeds it drove with beside it (`game_best.band.txt`, `game_best.speeds.txt`) |
| `generations.txt` | How many generations the map has been trained, and its best time and score |
| `brains\` | The saved best brains, each with the band and speeds it drove with (see "Saved brains") |
| `replays\` | The track's first finish and each faster one after it: the run as it was driven (`.run.txt`) and the game's own replay of it (`.Replay.Gbx`) (see "Replays of the best runs") |
| `wr.Replay.Gbx`, `wr.txt`, `wr_line.txt` | The map's world record, if imported: the replay, the run, and its path as a line |
| `blocks.txt` | The map's blocks: a `map` line, then one `x y z direction name flags` line per block, the grid cell of its lowest corner and the map's flags for it, which say which variant of the block it is (see "The map's blocks"). A file saved before the flags were kept is read again from the record's replay |
| `map_line.txt` | The line made from the map's blocks, with the record as its guide where the blocks can't say, saved by `--game map`, `--game wr` and `--game route`; it is `route.txt` too when the track had no line (see "The line from the map") |
| `train.log` | What the console printed during training, if you added `Tee-Object` |

A `.brain` file is plain text: the network shape on the first line, then each layer's weights (one line per node) and biases, then, for a brain trained with the myth, a `trust` line with its trust in each 100 m of it.

## Changing things

| To change | Where |
|---|---|
| Network size | `BrainShape` in `Evolution.cs`, used by the sim and the game. The first number must stay `Sensors.InputCount` and the last `Controls.OutputCount`. |
| What the outputs do | `Controls.FromOutputs` in `Car.cs` |
| Look-ahead distances | `LookAhead` in `Route.cs`. Changing it moves every input after it, so old brains drive wrongly; train new ones. |
| How far back it remembers | `Lags` in `Route.cs` (1, 2, 4, 8 s). Changing them moves the inputs after them, so old brains drive wrongly; train new ones. |
| Population, elites, mutation | The top of `Evolution.cs` (sim) and `GameTrainer` in `Game.cs` (game); `--population` for one game run |
| Sized mutation | `Smallest` (0.1) and `Largest` (4), the least and most a nudge is sized, and `Every` (4), which moments of a run it goes by, in `Sizing.cs`; `--mutation plain` for one run without it |
| The judge | `AheadMeters` (50 m), `WorstShare` (a quarter), `MarkedKeep` (0.1) and `Tolerance` (0.02 s) in `Judge.cs` |
| The gains net | `AheadSeconds` (2 s), `Margin` (2.5 m/s), `SteerStep` (0.3), `MostLessons` (8), `TeachLeast` and `TeachMost` (0.02 and 0.1), and `AlsoMutateChance` and `AlsoMutateAmount` (0: taught children aren't mutated as well) in `Gains.cs`; `--taught` for one run |
| Big jumps | `bigJumpShare`, `BigJumpChance`, `BigJumpMin` and `BigJumpMax` in `Game.cs`; `--big-jumps` for one game run |
| Explorers | `explorers` and `exploreGap` in `Game.cs`; `--explorers` and `--explore-gap` for one game run |
| Technique rewards | `RewardShare` (0.5), `MaxSeconds` (0.1 s), `ExitWindow` (30 m) and the speeds and angles in `Technique.cs`; `--tech-reward` for one game run |
| The myth | The constants at the top of `Myth.cs`: vision length, the earned and shadow distances, sparks, how fast trust rises and falls; `--no-myth` and `--myth-test` for one game run |
| Punishments | `Share` (0.5), `MaxSeconds` (0.1 s), `MinDrop` (2 m/s) and `Recovered` (1 m/s) in `Punish.cs`; `--punish` for one game run |
| The band | `MaxLines` (10), `Window` (5%) and `DistinctGap` (3 m) in `Band.cs` |
| Following a record across a cut in the route | `Lost` (20 m), `Found` (12 m) and `Reach` (400 m) in `Route.cs` |
| The dashboard's port | `DefaultPort` (8600) in `Dashboard.cs`; `--dashboard-port` for one game run |
| How many saved brains are kept | `KeepNewest` (10) in `History.cs`, plus the first and a middle one |
| Section length in the record comparison | `Section` (250 m) in `WorldRecord.cs` |
| A block's size, or which blocks count as drivable | `Sizes`, `OneCell`, `Below` and `KindOf` in `Blocks.cs` |
| The road on a block: its shape, which way it turns, how wide it is, which dirt road blocks run straight | `ShapeOf`, `Turns`, `Line0`, `RoadHalfWidth` and `DirtStraights` in `Blocks.cs` |
| The line from the map: what a jump, off-road dirt and grass cost, how far a jump can reach, the speed a car keeps through a turn, how many checkpoints get the exact best order | `JumpCost`, `OffRoadCost`, `TopSpeed`, `JumpReach`, `TurnSpeed` and `MostExact` in `MapLine.cs`; which blocks are walls and quarter-pipes, in `IsWall` and `IsQuarterPipe` |
| Where the record guides the map's line: how near the line counts as with the record, how much doubling back it takes, and how far off the record counts as out of reach | `Together` (20 m), `DoublesBack` (20 m) and `OutOfReach` (75 m) in `MapLine.cs` |
| The rays: their directions, reach and spacing | `RayAngles`, `RayReach` and `RayStep` in `Sensors` (`Route.cs`); the sim's spacing is `SimRayStep` in `Car.cs` |
| When a game run ends | `StallTime`, `MaxOffRoute` and `timeLimit` in `Game.cs` |
| How often the brain decides | `StepMs` in `TrackmaniaNN.as` (20 ms) |
| The first port | Set `TMNN_PORT` (default 8500) for every `--game` command |
| Sim car physics | The constants at the top of `Car` in `Car.cs` |

## When something goes wrong

- **Every car stops at the same place with "off the line"**: the leash (`MaxOffRoute` in `Game.cs`, 90 m) may be too tight for a shortcut, or the cars are leaving the track there. Train one generation without `--no-draw` and watch a window at that spot to tell which.
- **"port 8500: waiting for the game"** and nothing happens: the window isn't running, TMInterface isn't in the ModLoader profile (the game then starts with no TMInterface menu or console), or the plugin didn't load. Open TMInterface's console in that window; a plugin that failed to compile prints its error there, with the line number. The plugin list is under TMInterface's settings.
- **"no TMLoader at ..."**: install TrackMania ModLoader, or set `TMNN_TMLOADER` to the full path of `TMLoader.exe`.
- **"calibration unclear"**: the car didn't drive straight off the start or didn't turn. It tries again by itself; if it keeps failing, load a map with a straight start and run `dotnet run -- --game calibrate`.
- **The car steers the wrong way**: run `dotnet run -- --game calibrate`, then train again. A sim brain trained before the calibration learned a mirrored track; train it again too.
- **"was made for different inputs or outputs"**: the brain has more inputs or outputs than this version uses, so it can't be used. Train a new one. (A brain with fewer is widened instead; see "Which brain it starts from".)
- **Training stops moving and the console goes quiet**: one window has left the race (the menus, or a screen after the finish), and every other window waits for it, since a generation ends only when its last car does. After 10 seconds the console names the port: `port 8502: no car steps for 10 seconds`. Press Delete in that window to restart the race; the car it was driving then runs again from the start.
- **Training never starts, and every port prints `no car steps for 10 seconds (it sends nothing)`**: the windows are minimized outside a race (or minimized at all, with plugin 1.0). Restore them, and training starts. Minimize them again once `== gen 1 best` prints.
- **The show window doesn't finish with a brain that finished in training**: once the track has a run in its `replays\` folder, the show window plays that run back instead of driving a brain, and this no longer happens. It still drives a brain before then, or when you name one. Then most likely the band has changed since the brain was saved, and the brain is reading edges it wasn't trained with. Saved brains now keep their own band, and the show window drives them with it. While the newest saved brain is older than that, the show window drives each generation's best instead. The game speed may also play a part (see "Runs that don't repeat"), though on A02-Race the show window at speed 1 drove the 16.150 s brain in exactly its training time. A brain saved before its speeds and trust were kept whole can stall there too (see "Runs that don't repeat"); the next new best is saved whole.
- **The show window keeps showing the same run**, or `brains/` has only the first brain: a run is only saved when it finishes faster than the fastest run in the track's `replays\` folder, and a brain only when it beats the best time in the track's `generations.txt`. Both carry over between training runs. If training hasn't beaten them yet, they are still the best there is. If the console also prints `repeat:` lines, the game isn't repeating runs, which can keep the best time out of reach; see "Runs that don't repeat".
- **`port 8503: no car steps for 10 seconds (the game is still starting, or is at its sign-in screen)`**: the game in that window is asking for your profile, or whether to continue offline. Click through it. With `--map` the window then loads its map by itself; without it, load the map.
- **Every car in a window scores `0% (stalled at 3.0s)` after `--map` loaded its map**: the car is frozen at the start, whatever the brain does. Press Delete once in that window: the race restarts, and its cars drive. Do it soon, or stop training. A frozen window ends each car in a moment and takes the next, so it spoils most of the cars in a generation. Only the key frees it: TMInterface's own restart, its `press delete` command and a saved state loaded into a frozen window each left the car where it was. On Long Swirly all twelve loads in the ten training windows froze. The one load that didn't was in the show window, the only window that had signed in by itself; the others had been clicked through "continue offline". Why isn't known (see `FUTURE.md`).
- **`port 8503: the window dropped the connection`**: the window reloaded the plugin or closed. The car it was driving runs again. A window that reloaded is taken again in a moment (`port 8503: connected`). One that closed is named once more after 10 seconds, with the command that opens it again: `dotnet run --no-build -- --game launch 1 --port 8503`. Load the map in it and training takes it back; until then the generation waits for the car that window was driving.
- **"the run won't restart"**: the plugin couldn't rewind to the start. Restart the map in that window by hand.
- **The `--map` command does nothing**: type `map` and the file name into TMInterface's console to see what path it expects, then pass the same thing to `--map`. A name with a space in it needs quotes in the console, as in `map "My Challenges\Long Test.Challenge.Gbx"`; `--map` adds them itself.
