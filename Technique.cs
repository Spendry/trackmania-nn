using System;
using System.Collections.Generic;
using System.Linq;

// Technique rewards: a small score bonus for driving techniques (see tech.md), paid
// only where using one gained time.
//
// While a car drives, a Watch notes each stretch where it did something that looks
// like one of the techniques below (a "move"): a speedslide, a drift, a bugslide and
// so on, told apart by speed, the slide angle, which wheels slide, whether it is in
// the air, and its gas, brake and steering. After a finished run, each move's stretch,
// plus ExitWindow meters after it (so a slide that ruins the exit doesn't count), is
// timed against the best run's speeds on the same stretch. Only stretches where the car
// was faster pay. The bonus is RewardShare of each second gained, at most MaxSeconds a
// run, so a car can only pass a faster finisher by less than half of what its
// techniques gained, and a car that gained nothing with them gets nothing. The
// generation's best is still the best run without bonuses (see GameTrainer), so a
// bonus only changes which of the others are kept for breeding.
//
// A technique that gains time but costs it back later in the run still scores a
// little. That is the point: it keeps the brain that found it in the elites long
// enough for its children to learn the exit. Runs that didn't finish get no bonus.
public static class Techniques
{
	public static float RewardShare = 0.5f;      // of each second gained, in seconds of finish time (0: off)
	public const float MaxSeconds = 0.1f;        // the most a run's bonus is worth, in seconds of finish time
	public const float ExitWindow = 30f;         // meters after a move whose time counts with it
	public const float MinMoveTime = 0.05f;      // seconds: shorter moves are noise

	// The speeds the techniques start at (m/s), from tech.md.
	public const float DriftSpeed = 53f;         // about 191 km/h
	public const float SpeedslideSpeed = 105f;   // a little under 400 km/h, so it can be found from below
	public const float AutoslideSpeed = 166f;    // about 598 km/h

	public enum Kind { Speedslide, Drift, Neoslide, Bugslide, Autoslide, BrakeTap, Release, Wiggle, Airbrake }
	public static readonly string[] Names = { "speedslide", "drift", "neoslide", "bugslide", "autoslide", "brake tap", "release", "wiggle", "airbrake" };

	public class Move
	{
		public Kind kind;
		public float from, to;   // along the route
	}

	// Watches one run, a step at a time.
	public class Watch
	{
		public readonly List<Move> moves = new List<Move>();
		readonly float[] openTime = new float[Names.Length];
		readonly float[] openAt = new float[Names.Length];
		float lastBrake = float.NegativeInfinity;
		float brakeOnTime = -1f, brakeOnAt;
		bool brakeOnSliding;
		readonly List<float> flips = new List<float>();
		float lastSteerSign;

		public Watch()
		{
			for(int k = 0; k < openTime.Length; k++) openTime[k] = -1f;
		}

		// slideAngle: sideways speed over speed (-1 to 1); grounded: the share of wheels on the ground.
		public void Step(float time, float along, float speed, float slideAngle, float frontSlip, float rearSlip, float grounded, Controls c)
		{
			bool onGround = grounded >= 0.75f, inAir = grounded <= 0f;
			bool sliding = frontSlip > 0 || rearSlip > 0;
			float angle = Math.Abs(slideAngle), steer = Math.Abs(c.Steer);
			bool braked = c.Brake || time - lastBrake < 0.3f;

			Set(Kind.Speedslide, onGround && sliding && !c.Brake && speed > SpeedslideSpeed && angle >= 0.02f && angle <= 0.35f, time, along);
			Set(Kind.Drift, onGround && rearSlip > 0 && braked && steer > 0.3f && speed > DriftSpeed && angle > 0.1f && angle < 0.7f, time, along);
			Set(Kind.Neoslide, onGround && rearSlip > 0 && braked && steer > 0.3f && speed > 15f && speed <= DriftSpeed && angle > 0.1f && angle < 0.7f, time, along);
			Set(Kind.Bugslide, onGround && c.Gas && c.Brake && steer > 0.3f && angle >= 0.7f, time, along);
			Set(Kind.Autoslide, onGround && sliding && !c.Brake && steer > 0.95f && speed > AutoslideSpeed, time, along);
			Set(Kind.Release, onGround && !sliding && !c.Gas && !c.Brake && steer > 0.3f && speed > 15f, time, along);
			Set(Kind.Airbrake, inAir && c.Brake, time, along);

			// Wiggle: three or more changes of steering side within 0.6 s, steering hard, sliding.
			float sign = c.Steer > 0.5f ? 1f : c.Steer < -0.5f ? -1f : 0f;
			if(sign != 0 && lastSteerSign != 0 && sign != lastSteerSign && sliding) flips.Add(time);
			if(sign != 0) lastSteerSign = sign;
			flips.RemoveAll(t => time - t > 0.6f);
			Set(Kind.Wiggle, flips.Count >= 3, time, along);

			// Brake tap: a press of 0.2 s or less, started while sliding.
			if(c.Brake && brakeOnTime < 0)
			{
				brakeOnTime = time;
				brakeOnAt = along;
				brakeOnSliding = sliding;
			}
			else if(!c.Brake && brakeOnTime >= 0)
			{
				if(brakeOnSliding && time - brakeOnTime <= 0.2f) moves.Add(new Move { kind = Kind.BrakeTap, from = brakeOnAt, to = along });
				brakeOnTime = -1f;
			}
			if(c.Brake) lastBrake = time;
		}

		void Set(Kind k, bool on, float time, float along)
		{
			int i = (int)k;
			if(on && openTime[i] < 0)
			{
				openTime[i] = time;
				openAt[i] = along;
			}
			else if(!on && openTime[i] >= 0)
			{
				if(time - openTime[i] >= MinMoveTime && along > openAt[i]) moves.Add(new Move { kind = k, from = openAt[i], to = along });
				openTime[i] = -1f;
			}
		}

		// Closes the moves still going when the run ends.
		public void End(float time, float along)
		{
			for(int k = 0; k < openTime.Length; k++) Set((Kind)k, false, time, along);
		}
	}

	// The seconds the run's moves gained on the best run (reference), counting each bit of
	// road once and only the stretches that gained, and the techniques used on those
	// stretches. 0 without a finished reference.
	public static float Gain(List<Move> moves, DriveMemory run, SpeedProfile reference, out string used)
	{
		used = "";
		if(moves.Count == 0 || reference == null || reference.lapTime <= 0) return 0f;
		SpeedProfile mine = SpeedProfile.FromRun(run, reference.binSize);
		if(mine == null) return 0f;

		// merge overlapping stretches (each with its exit window)
		List<Move> sorted = moves.OrderBy(m => m.from).ToList();
		List<KeyValuePair<float, float>> stretches = new List<KeyValuePair<float, float>>();
		List<HashSet<Kind>> kinds = new List<HashSet<Kind>>();
		foreach(Move m in sorted)
		{
			float a = m.from, b = m.to + ExitWindow;
			int last = stretches.Count - 1;
			if(last >= 0 && a <= stretches[last].Value)
			{
				stretches[last] = new KeyValuePair<float, float>(stretches[last].Key, Math.Max(b, stretches[last].Value));
				kinds[last].Add(m.kind);
			}
			else
			{
				stretches.Add(new KeyValuePair<float, float>(a, b));
				kinds.Add(new HashSet<Kind> { m.kind });
			}
		}

		float gain = 0f;
		HashSet<Kind> paid = new HashSet<Kind>();
		float end = mine.speeds.Length * mine.binSize;
		for(int i = 0; i < stretches.Count; i++)
		{
			float a = stretches[i].Key, b = Math.Min(stretches[i].Value, end);
			float g = Seconds(reference, a, b) - Seconds(mine, a, b);
			if(g <= 0) continue;
			gain += g;
			paid.UnionWith(kinds[i]);
		}
		used = string.Join(", ", paid.OrderBy(k => k).Select(k => Names[(int)k]));
		return gain;
	}

	// Seconds a profile takes from a to b along the route.
	public static float Seconds(SpeedProfile p, float a, float b)
	{
		float t = 0f;
		for(int bin = (int)(a / p.binSize); bin * p.binSize < b; bin++)
		{
			float lo = Math.Max(a, bin * p.binSize), hi = Math.Min(b, (bin + 1) * p.binSize);
			if(hi > lo) t += (hi - lo) / Math.Max(1f, p.At(bin * p.binSize));
		}
		return t;
	}

	// The bonus, in seconds of finish time.
	public static float Bonus(float gain) { return Math.Min(MaxSeconds, RewardShare * gain); }
}
