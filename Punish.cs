using System;
using System.Collections.Generic;
using System.Linq;

// Punishments: a run's score is lowered for something it did that cost time and
// bought nothing. There are two: speed lost for nothing, and hitting a wall (see Walls
// below). Speed lost for nothing is the other side of technique rewards (see
// Technique.cs), and it is measured the same way.
//
// A car loses speed where it brakes, lifts, slides wide or touches a wall. That can
// pay: braking into a corner sets up a faster way out of it. So a fall in speed is
// punished only where it didn't pay. After a run, each stretch where the car's speed
// fell, plus ExitWindow meters after it, is timed against the best run's speeds on the
// same stretch. The stretch counts as lost for nothing when the car took longer over
// it than the best run did, and at the end of it was going no faster than the best run
// was there. A car that came out of the stretch faster than the best run isn't
// punished for it, since the speed it gave up may pay yet. Nor is a run that beat the
// best run's time: whatever it gave up, it finished faster.
//
// A hill, a landing or a corner that every car must slow for costs the best run speed
// too, so it only counts against a car that lost more time there than the best run did.
//
// The punishment is Share of each second lost, at most MaxSeconds a run, taken off the
// car's score as if its finish time were that much more. So it can only drop a car
// behind one that finished up to MaxSeconds slower. It changes which cars are kept for
// breeding, never which run is the generation's best (see GameTrainer).
//
// Only a finish is punished, and only against a best run that finished, as with
// technique rewards. Until a track has a finish, the best run is the one that got
// furthest, and it may have got there at speeds no car can hold to the finish. When
// unfinished runs were held to it, the first finish came later in the sim (README,
// "What the sim says").
public static class Punish
{
	public static float Share = 0.5f;        // of each second lost, in seconds of finish time (0: off)
	public const float MaxSeconds = 0.1f;    // the most a run's punishment is worth, in seconds of finish time
	public const float MinDrop = 2f;         // m/s: a fall in speed smaller than this is noise (about 7 km/h)
	public const float Recovered = 1f;       // m/s back up from its lowest: the fall is over
	public const float ExitWindow = Techniques.ExitWindow;   // meters after a fall whose time counts with it

	// A stretch of the route where speed was lost for nothing, and the seconds it cost.
	public struct Stretch
	{
		public float from, to, seconds;
	}

	// The seconds a finish lost to falls in speed that didn't pay, against the best run
	// (reference): 0 unless both finished. places is how many stretches that was, and
	// worst the one that cost the most. Each bit of road counts once.
	//
	// The run's positions and the reference's bins are in the route's units and its
	// speeds are in m/s. metersPerUnit is 1 in the game, where the route is in meters,
	// and Track.MetersPerPixel in the sim, where it is in pixels.
	public static float Lost(DriveMemory run, bool finished, float time, SpeedProfile reference, float metersPerUnit,
		out int places, out Stretch worst)
	{
		places = 0;
		worst = new Stretch();
		if(reference == null || run == null || run.speeds.Count < 2) return 0f;
		if(!finished || reference.lapTime <= 0) return 0f;   // only a finish, against a best run that finished
		if(time < reference.lapTime) return 0f;              // it finished faster
		SpeedProfile mine = SpeedProfile.FromRun(run, reference.binSize);
		if(mine == null) return 0f;

		// the falls, each with its exit window, merged where they overlap
		float exit = ExitWindow / metersPerUnit;
		List<Stretch> stretches = new List<Stretch>();
		foreach(Stretch fall in Falls(run))
		{
			int last = stretches.Count - 1;
			if(last >= 0 && fall.from <= stretches[last].to)
				stretches[last] = new Stretch { from = stretches[last].from, to = Math.Max(stretches[last].to, fall.to + exit) };
			else
				stretches.Add(new Stretch { from = fall.from, to = fall.to + exit });
		}

		// only the road both runs covered can be compared
		float end = Math.Min(mine.speeds.Length, reference.speeds.Length) * reference.binSize;
		float lost = 0f;
		foreach(Stretch s in stretches)
		{
			float a = s.from, b = Math.Min(s.to, end);
			if(b <= a) continue;
			float seconds = (Techniques.Seconds(mine, a, b) - Techniques.Seconds(reference, a, b)) * metersPerUnit;
			if(seconds <= 0) continue;                                    // no slower than the best run
			float last = b - reference.binSize / 2;
			if(mine.At(last) > reference.At(last)) continue;              // it came out faster: it may pay yet
			lost += seconds;
			places++;
			if(seconds > worst.seconds) worst = new Stretch { from = a, to = b, seconds = seconds };
		}
		return lost;
	}

	// The punishment for that many seconds lost, in seconds of finish time.
	public static float Penalty(float lost) { return Penalty(lost, Share); }
	public static float Penalty(float lost, float share) { return Math.Min(MaxSeconds, share * lost); }

	// --- wall hits ---------------------------------------------------------------------
	//
	// The game says when the car's body touches a wall (its lateral contact; plugin 1.3
	// sends it with every step). Each hit takes WallSeconds off the run's score, as if its
	// finish time were that much more, and at most WallMax for each kilometer of the
	// track. A hit already costs the car the speed it loses, so this is small: it sets
	// apart cars that got as far, or finished as fast, with fewer hits. Every run is
	// punished for its hits, finished or not, since an unfinished run's hits need no best
	// run to be measured against.
	//
	// The game's flag also comes on for a few hundredths of a second with no wall near:
	// in the game every car showed it twice in its first second, in the middle of the
	// road, as it threw its steering over. Those cost no speed. So a touch is a hit only
	// once it has lasted WallLong, or cost the car WallLoss of its speed.
	public static float WallSeconds = 0.02f;   // a hit's punishment, in seconds of finish time (0: off)
	public const float WallMax = 0.5f;         // the most a run's hits are worth, in seconds of finish time for each km of the track
	public const float WallClear = 0.2f;       // seconds clear of the wall before a touch is a new one
	public const float WallAgain = 0.5f;       // a touch that goes on counts as a hit again this often
	public const float WallLong = 0.1f;        // a touch is a hit once it has gone on this long without a break,
	public const float WallLoss = 0.02f;       // or once the car is this share slower than before it
	public const float WallAfter = 0.1f;       // the speed is watched this long after a short touch ends

	// A run's wall hits, counted as the car drives.
	public class Walls
	{
		public int hits;
		public List<float> at = new List<float>();   // where along the route each hit was
		float lastTouch = float.NegativeInfinity, counted = float.NegativeInfinity;
		float beganAt, before, free = -1f, unbroken;
		bool wasTouching, decided = true;   // decided: this touch is a hit already, or there is none

		// One step of the run: its race time in seconds, how far along the route the car
		// is, its speed in m/s, and whether its body has touched a wall since the step before.
		public void Step(float time, float along, float speed, bool touching)
		{
			if(free < 0) free = speed;
			// the loss rule needs a speed to lose: a car standing against a wall has none
			bool slower = before >= 1f && speed <= before * (1f - WallLoss);
			if(touching)
			{
				if(time - lastTouch > WallClear)
				{
					// a new touch: where it began, and the speed the car had before it
					beganAt = along;
					before = free;
					decided = false;
					slower = before >= 1f && speed <= before * (1f - WallLoss);
				}
				unbroken = wasTouching ? unbroken + (time - lastTouch) : 0f;
				lastTouch = time;
				if(decided)
				{
					if(time - counted >= WallAgain) Hit(time, along);
				}
				else if(unbroken >= WallLong - 0.0001f || slower) Hit(time, beganAt);
			}
			else
			{
				if(!decided && time - lastTouch <= WallAfter + 0.0001f && slower) Hit(time, beganAt);
				if(time - lastTouch > WallClear) free = speed;
			}
			wasTouching = touching;
		}

		void Hit(float time, float along)
		{
			hits++;
			at.Add(along);
			counted = time;
			decided = true;
		}

		// "none", or how many times and where, such as "3 times, at 410 m, 980 m and 2210 m".
		public string Describe()
		{
			if(hits == 0) return "none";
			int shown = Math.Min(at.Count, 4);
			string[] places = at.Take(shown).Select(a => a.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " m").ToArray();
			string where = shown == 1 ? places[0] : string.Join(", ", places.Take(shown - 1)) + " and " + places[shown - 1];
			return (hits == 1 ? "one once" : "one " + hits + " times") + (hits > shown ? ", first at " : ", at ") + where;
		}
	}

	// The most a run's wall hits are worth on a track that long, in seconds of finish time.
	public static float WallCap(float trackLength) { return WallMax * Math.Max(1f, trackLength / 1000f); }

	// The punishment for that many wall hits on a track that long, in seconds of finish time.
	public static float WallPenalty(int hits, float trackLength) { return Math.Min(WallCap(trackLength), WallSeconds * hits); }

	// The stretches of a run where its speed fell: from where the speed was highest to
	// where it was lowest, once it has fallen by MinDrop. A fall is over when the speed
	// is back up by Recovered from its lowest, or the run ends.
	static List<Stretch> Falls(DriveMemory run)
	{
		List<Stretch> falls = new List<Stretch>();
		float reach = run.along[0];                    // the furthest along the route so far
		float peak = run.speeds[0], peakAt = reach;    // the highest speed since the last fall, and where
		float low = 0, lowAt = 0;                      // the lowest speed of the fall going on, and where
		bool falling = false;
		for(int i = 1; i < run.speeds.Count; i++)
		{
			float v = run.speeds[i];
			reach = Math.Max(reach, run.along[i]);
			if(!falling)
			{
				if(v >= peak) { peak = v; peakAt = reach; }
				else if(v <= peak - MinDrop) { falling = true; low = v; lowAt = reach; }
			}
			else if(v < low) { low = v; lowAt = reach; }
			else if(v >= low + Recovered)
			{
				if(lowAt > peakAt) falls.Add(new Stretch { from = peakAt, to = lowAt });
				falling = false;
				peak = v;
				peakAt = reach;
			}
		}
		if(falling && reach > peakAt) falls.Add(new Stretch { from = peakAt, to = reach });
		return falls;
	}
}
