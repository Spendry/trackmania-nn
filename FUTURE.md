# Future updates

Ideas that aren't built yet, kept here until one is worth building. For techniques the brain could learn with new inputs, see the end of `tech.md`.

## Ranking brains across maps

Nothing compares brains from different maps now. Each track's saved bests only count runs on that map, and a new track starts from whichever track's `game_best.brain` was written last, not from the brain that drives best overall.

A ranking would drive each track's newest saved brain on every track that has a world record, divide each finish time by that map's record, and average the ratios, so a 17.4 s run on A02 (record 15.28 s, 114%) and a 24.7 s run on A01 (record 23.78 s, 104%) are on the same scale. A run that doesn't finish counts as a failure on that map. The brain with the best average generalises best, and would be the one to start a new map from. It could be a command such as `--game rank`.

A smaller step first: print the ratio in the record comparison line, as in `vs WR 15.280s (player): +2.140s (114.0%)`.

## The dip after a new best

Input 14 compares the car's speed with the best run's at the same point. When a generation sets a faster finish, that best run replaces the reference, so the best brain sees different inputs in the next generation and can drive worse: on A02, the 17.400 s brain drove 18.030 s the generation after. The band (inputs 19 and 20) changes the same way whenever the kept lines change. Two ways to soften it: change the reference less often (only for a finish some margin faster), or blend the new run's speeds into the old reference instead of replacing it.

## The judge against a real record

The judge (`--mutation judged`) was made to compare a run with the world record, and it has only been tried in the sim, which has none. There it did as well as sized mutation and no better (README, "What the sim says"). The test it still needs is in the game: one track trained twice from the same brain, once as it is, with sized mutation, and once with `--mutation judged`, to see whether the record's marks find time that sizing alone doesn't.

A guess at why the marks added nothing in the sim: the network is small, so most weights work at most moments of a run. Marking a quarter of the moments then moves each weight's pull only a little, and the sizes come out close to sized mutation's. Measuring how far the two sets of sizes differ would settle it. If they barely differ, the judge needs a stronger way to act on its marks than the pull.

## Lessons that hold up

The gains net learns what follows an action, and that carries between tracks. But its lessons, the actions it expects more from than the driver's own, don't gain speed when they are forced on the sim's car (README, "What the sim says"). It has only watched what drivers chose to do, so it can't tell what an action causes from what usually goes with it. Three ways to give it that:

- **Try each lesson before teaching it.** The sim can drive a run again with one action changed, and a lesson would be taught only if the changed run went better. In the game this needs TMInterface's save states, to go back to the lesson's moment, and `TrackmaniaNN.as` doesn't use them yet. In the test, a random action made the run better about as often as a lesson did, so the gains net would only earn its place here once its lessons pass more often than random ones.
- **Let it see actions tried on purpose.** A few cars in each generation would take a random action for a moment, somewhere in their run. Those moments show what an action does when nothing else is different, which a driver's own choices never show.
- **Compare a child with its parent.** A mutated child drives like its parent up to the first moment it does something else. What follows that moment, against what followed it for the parent, is a small experiment that every generation already runs once per child.

Until one of these works, `--taught` stays at 0.

## Rays that see a dirt road's fences

The rays leave out the dirt under a tarmac road, so a ray stops at the road's border (README, "The rays"). Under a dirt road the dirt still counts, and a ray reads straight through the road's fence. Leaving it out there too was tried against the records. A02-Race's run would then be off the road on 16 of its 150 samples, where it is on 1 now, and B03-Race's on 3 of its 241. Both drive the dirt beside a dirt road inside the road's own cell: beside a curve, a checkpoint, the pieces that join dirt road to tarmac and to high dirt road, and twice beside a fenced straight. So some dirt roads have no border, or they are wider than the 12 m a side the model gives them. It needs each kind of dirt road's width and fences, block by block.

## A replay the game ends itself

The show window has the game save its own replay of each run it plays back (README, "Replays of the best runs"). That file holds the car's path, its checkpoint times and its finish, but its header has no time and no driver's name, because the plugin keeps the game from ending the race so that it can rewind. If the show window let its one real-start run end as a race normally ends, the game would write a replay like any a person drives. The window would then sit on the finish screen, and getting it back into the race means loading the map again. First open one of today's replays in the game's replay viewer: if it plays and the missing header doesn't matter, this isn't needed.

## Rounder lines across open floor

Across open floor the line from the map goes from the center of one cell to the next, and smoothing rounds its corners over only 10 m each way. Where a fast run takes one wide arc, the line can jog: on D13-Race it crosses a junction in two right-angle steps, 28 m from the run. Two ways of widening the smoothing were tried, and both made tighter corners where open floor meets road: 2 to 3 m of radius on A02-Race, where it had been 8 m. A fit that holds both ends of an open stretch and rounds only what lies between might do it.

## Punishments in the game

The punishment for speed lost for nothing made no difference to lap times in the sim (README, "What the sim says"), and it hasn't been run in the game. The test it needs there is one track trained twice from the same brain, once as it is and once with `--punish 0`.

More than half of the sim's finishes lost enough to get the whole 0.1 s, so the punishment tells few of them apart. Sizing it by where a finish stands among the generation's finishes, in place of seconds, would tell more of them apart without making it worth more.

Other things that cost time could be punished the same way, once there is a way to tell they didn't pay: steering that saws from side to side, a slide held past the corner, time in the air that a lower jump would save.

The punishment for wall hits (README, "Wall hits") has only been checked for its counting, in two short runs in the game. Whether it changes how fast a brain learns a track isn't measured. The test is the same one, with `--wall-hit 0` for the second run.

The game's wall signal also comes on for a moment with no wall near, as a car throws its steering over in its first second. What it is reporting there isn't known. The rule that leaves those touches out (0.1 s long, or 2% of the car's speed) was sized on one map, and a second map would show whether it holds.

## A map that loads frozen

A map loaded by TMInterface's `map` command can leave the car frozen at the start: it stands still under full gas, though the race time runs. On Long Swirly all twelve loads in the ten training windows did. Pressing Delete in the window frees it, and nothing sent through TMInterface has: its own restart of the race, its `press delete` command and a saved state loaded into the window each left the car where it was. The one load that didn't freeze was in the show window, the only window that had signed in by itself; the ten others had been clicked through "continue offline", so the offline profile is the first thing to check. What a frozen window shows hasn't been looked at either.

Until the cause is known, the trainer could at least notice. A window that comes into a race from the menus would hold the gas for a second before it is given cars. If the car hasn't moved, the window is named and left out until it does, where it now takes car after car and scores each 0%.

## The glass road's shape

The glass road (`ControlRoadGlass`) counts as floor across its whole cell, so a side ray on it reads to the cell's edge, 16 m from its middle, where a road block's road ends at 12 m. The map stores which piece each cell is, a straight, a corner or an end, in the block's flags. Reading that would give the glass road a center line and a width like any other road. Long Test has eight cells of it to check against: four straights, two corners and two ends.
