# TMNF techniques, for later

A reference for future work: the driving techniques, air tricks and physics bugs of TrackMania Nations Forever, and whether this project's neural net could learn each one. The full list, with how each works and how to do it, is Sam's page [TMNF Tech](https://claude.ai/artifact/Gg4TsBCHJ9HWufw1rSFhx5). It draws on the community Trackmania Wiki: [List of TMNF tricks](https://www.trackmania.wiki/wiki/List_of_TMNF_tricks) and [Category: Tricks](https://www.trackmania.wiki/wiki/Category:Tricks).

The last column says what the net has for each technique:

- **Can try**: it has the controls and inputs the technique needs, so evolution can find it.
- **Blind**: it has the controls but not the input that tells it when, so it could only find the technique by chance on one spot of one track.
- **No**: it would need a control or input it doesn't have, or the technique is for other kinds of map.

What the net has (see "How the brain works" in the README): gas and analog steering, plus a brake it can hold together with gas. It sees the racing line ahead, its offset from the line, speed, which axles slide, speed changes over the last 1 to 8 seconds, speed against the best run at this point, time since it last braked, the slide angle, how many wheels touch the ground, vertical speed, its room to each edge of the band, the record's line during a vision of the myth, and five rays that read how far the road goes ahead and to each side.

The rays read the map's modeled road (see "The rays" in the README). They end where the road ends: at a gap, at grass, at a block that isn't road, and on a road with borders about where the border is. Floor blocks count as road across the whole cell, apart from open dirt in a cell where a tarmac road stands on it: there the road's border is the edge. Walls and loops are floor blocks in the model, so a ray runs on into a wall, and nothing tells the net that what stopped a ray was a wall rather than a drop. It has no surface type, and doesn't know its gear, engine speed, pitch or roll.

Training pays a small bonus for some of these when they gain time on the best run: speedslide, drift, neoslide, bugslide, autoslide, brake taps, release, wiggle and airbrake (see "Technique rewards" in the README).

Tags: RTA is usable in normal play, TAS is mostly found with tool-assisted runs, and Hazard is a bug to avoid.

## Driving

| Technique | Tags | What it does | The net |
|---|---|---|---|
| Drift | RTA | Brake while steering above about 191 km/h; the rear steps out and the car rotates into the turn | Can try |
| Neoslide | RTA | Steer, let go, then steer and brake together to force a slide below drift speed | Can try |
| Speedslide | RTA | Above about 400 km/h on road, a slide at the right small angle gains speed | Can try, with the slide angle input; few A01-Race sections are that fast, but A03-Race's last turn is (the nets take it at about 408 km/h) |
| Autoslide | RTA | Full steering above about 598 km/h slides the car without braking | Can try where the track is that fast |
| Brake taps | RTA | Each brake press in a slide changes its angle | Can try |
| Noslide | RTA | Grip turn on steering alone, no slide | Can try; it is what the net does now |
| Release | RTA | Lift off gas to tighten the line without sliding | Can try |
| Wiggle | RTA | Quick left-right steering keeps dirt or grass sliding at a speed-gaining angle | Can try on dirt and grass, but the net can't tell the surface |
| Backwards driving | RTA | Driving or sliding in reverse to build speed | No: no reverse |
| Body roll | RTA | Timing turns around the car's lean | Blind: no roll input |
| Gear management | RTA | Shifting on straights, not inside slides | Blind: no gear input |

## Air

| Technique | Tags | What it does | The net |
|---|---|---|---|
| Airbrake | RTA | Brake in the air stops the nose dipping, so the car lands flat | Can try, with the wheels-on-the-ground input and the separate brake |
| Countersteer | RTA | Steering in the air or on landing corrects rotation | Can try, partly: it knows it is in the air but not its pitch or roll |
| Airtime reduction | RTA | A lower, shorter jump puts the car back on the ground sooner | Can try, with vertical speed |
| Roofhit | RTA | Clipping an object with the roof pushes the car down | Blind |
| Free fall | RTA | Gas while falling makes the car fall faster | Can try |
| Ass bounce, meme bounce | RTA | Landing rear-first to hop an obstacle or tip the nose down | Blind |
| Ramp flips and cuts | RTA | Taking a ramp off-centre changes the jump | Blind |

## Physics bugs

| Technique | Tags | What it does | The net |
|---|---|---|---|
| Bugslide | RTA | Gas, brake and steering with the car about 90° to its travel: sideways grip drops to 1% and it turns far tighter than a drift | Can try, with the separate brake and the slide angle input |
| Uberbug | TAS, RTA | A bugslide into a wall or object can give a large speed gain | Blind: the rays don't tell a wall or object from the road's edge |
| Nosebug, noseboost, nose spin | RTA, TAS | Holding gas and brake while steering with the car on its nose swings it round, and can add speed | Blind: no pitch input |
| Edge bug | TAS, RTA | Hitting a block edge throws the car up | Blind |
| Rammstein bug | RTA, Hazard | A wheel on the raised border gets lifted; used on A03-Race to cut airtime | Blind |
| Bluebug | RTA, Hazard | The blue stripe inside some turns lifts a wheel; can cut airtime on A01-Race | Blind, and rare even for players |
| Landing bug | Hazard | Landing on a seam or border causes a bad collision | Avoids it only by chance |
| Gearbug | Hazard | After a big speed spike the gear never changes | No |
| Turtling | RTA | Rocking an upside-down car along, or back onto its wheels | No: runs end when the car stalls |
| Tombug, trinbug, teleport, elevator | RTA, TAS | Clipping through blocks to skip parts of the map | No |

## Walls and obstacles

| Technique | Tags | What it does | The net |
|---|---|---|---|
| Wallbang | RTA | A diagonal wall hit keeps most of the speed and turns the car without braking | Blind: on a road with borders the rays see the road's edge, about where the border is, but not whether it is a wall or a drop; and the 90 m leash ends runs that stray far |
| Wallhug | RTA, TAS | Riding lightly along a wall for a tighter line, so the car covers less distance | Can try, partly, on a road with borders: the side rays read the room to the road's edge, about where the border is. A platform wall reads as more road. No technique reward; the shorter line still pays through the finish time |
| Overwall | TAS | Climbing over a wall at the right speed and spot | No |
| Wallride, wheel climbs, stadium climb | RTA | Riding walls or block tops to reach other routes | Can try where the map's line goes over a wall: the line from the map rides the walls and loops of D12-Speed and C03-Acrobatic. The line has no height and the net no pitch or roll, and no net has trained on those maps yet. Elsewhere, No: it can't see a wall to climb |

## Boosters and freewheel

| Technique | Tags | What it does | The net |
|---|---|---|---|
| Heftrick | RTA | Missing the weaker roulette boosters keeps the 200% boost longer | Blind: it doesn't see boosters |
| Anti-booster skips, reverse booster trick | RTA | Getting past or using boosters in unusual ways | No |
| Freewheel skips | RTA | Not touching the freewheel block keeps the engine on | No |

## Start and finish

| Technique | Tags | What it does | The net |
|---|---|---|---|
| Bug finish, bug checkpoint | RTA | The triggers don't match the visible block; crossing turned about 23° triggers earliest | Can try, as the last steering before the line |
| Start trick | RTA, TAS | Leaving the start block off its side or ramp is faster | Can try, if the route allows it |
| G-start, checkpoint climb | RTA | Bugging through the start block, or climbing a checkpoint | No |

## Trial and RPG

Spiderman trick, pipe dance, pipe balance, flow trick and water bounces are for Trial and RPG maps. The net is trained on race tracks and has none of the inputs these need.

## Ideas this list suggests

- A pitch and roll input (from the rotation matrix the plugin already sends) would let the net see nosebugs and body roll, and know when it is on a wall or upside down in a loop.
- The rays (inputs 24 to 28) stop where the modeled road ends and read walls as road. Rays that stop at walls, and tell a wall from a drop, would make wallbangs and wallhugs findable.
- A line with height would say where to be on a wall or in a loop; the line now has only x and z.
- The surface under each wheel (TMInterface's contact material) would let it tell road from dirt and grass.
