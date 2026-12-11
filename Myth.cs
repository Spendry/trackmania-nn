using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// The myth: the world record's line, which no brain steers by and none is shown in
// full. A car only glimpses it, in visions that last a second:
//   - earned: it comes within NearRadius of the record's line after being FarRadius
//     or more away from it, as if getting close to the legend's path brought a flash
//     of it;
//   - sparks: a few places along the route (about one 10 m stretch in SparkEvery)
//     give a vision to any car passing through them, the first time it does.
// The shadow: a car that stays within ShadowRadius of the record's line for more than
// ShadowTime sees nothing more until it leaves. Following the legend one to one
// shows you nothing; a glimpse, taken somewhere of your own, is what the myth gives.
//
// Trust: each brain carries how much it trusts the myth, one value for each Section
// meters of the route, from 0 to 1. A vision is seen only as clearly as the brain
// trusts that part of the myth (its three inputs are scaled by it). After each run a
// brain learns, section by section, from how it did against its parent there:
//   - it saw a vision in that section and was quicker through it than its parent
//     was: the epiphany paid, and trust rises (Believe);
//   - it spent most of the section in the shadow and was not quicker: it followed
//     the myth to the letter and got nowhere, and trust falls (Doubt).
// Its children inherit what it learned. So a lineage keeps the parts of the myth
// that helped it and stops seeing the parts that held it back, and the weights,
// which evolve as usual, decide what a brain does with what it sees.
public static class Myth
{
	public const int Count = 3;              // inputs: how clearly it is seen, where it goes, how far off it the car is
	public const float Section = 100f;       // meters of route.txt per trust value
	public const float VisionTime = 1f;      // seconds a vision lasts
	public const float NearRadius = 5f;      // coming this close to the record's line earns a vision...
	public const float FarRadius = 8f;       // ...after being this far from it
	public const float ShadowRadius = 2f;    // closer than this is in its shadow...
	public const float ShadowTime = 1f;      // ...once it has stayed there this long
	public const float StartGrace = 2f;      // the start, where every line is the same, is nobody's shadow
	public const int SparkEvery = 8;         // about one 10 m stretch in this many is a spark
	public const float SeeAhead = 50f;       // the vision shows where the record's line goes this far ahead
	public const float Believe = 0.2f;       // trust rises this share of the way to 1 when an epiphany paid
	public const float Doubt = 0.8f;         // and is multiplied by this after following it got nowhere
	public const float MinTrust = 0.02f;
	public const float StartTrust = 0.5f;
	public const float ShadowShare = 0.5f;   // "most of the section"

	public enum Mode { Normal, Off, Always }

	public static int Sections(Route route) { return Math.Max(1, (int)Math.Ceiling(route.length / Section)); }
	public static int SectionOf(float s, int sections) { return Math.Max(0, Math.Min(sections - 1, (int)(s / Section))); }

	// Where each section ends along the route, for timing them (the last stops a
	// little short of the end, which a finishing car may not be measured past).
	public static float[] SectionEnds(Route route)
	{
		int n = Sections(route);
		return Enumerable.Range(1, n).Select(k => Math.Min(k * Section, route.length - 3f)).ToArray();
	}

	// A brain's trust for this route: kept if it has one of the right length, otherwise
	// StartTrust (a brain new to the myth, or from another map, is neither believer nor sceptic).
	public static void Ready(NN brain, Route route)
	{
		int n = Sections(route);
		if(brain.trust == null || brain.trust.Length != n) brain.trust = Enumerable.Repeat(StartTrust, n).ToArray();
	}

	public static bool IsSpark(float s)
	{
		uint h = (uint)(int)Math.Floor(s / 10f) * 2654435761u;
		h ^= h >> 15;
		h *= 2246822519u;
		h ^= h >> 13;
		return h % SparkEvery == 0;
	}

	// The time a run took through each section, from its times along the route; NaN for
	// sections it didn't get through.
	public static float[] Splits(Route route, GameTrainer.Result r)
	{
		float[] ends = SectionEnds(route);
		float[] at = WorldRecord.TimesAt(route, r.memory.Times, r.memory.along, ends);
		float[] splits = new float[ends.Length];
		for(int k = 0; k < ends.Length; k++)
		{
			float from = k == 0 ? 0f : at[k - 1];
			splits[k] = at[k] - from;   // NaN if either is
		}
		return splits;
	}

	// What a brain learns from its run (see the top of this file). Changes its trust;
	// its children are copied from it afterward, so they inherit the change.
	// Returns how many sections it came to believe more and how many less.
	public static void Learn(NN brain, Route route, GameTrainer.Result r, out int believed, out int doubted)
	{
		believed = doubted = 0;
		Ready(brain, route);
		float[] splits = Splits(route, r);
		float[] parent = brain.parentSplits;
		brain.runSplits = splits;
		Run m = r.myth;
		if(parent == null || m == null || parent.Length != splits.Length) return;
		for(int k = 0; k < splits.Length; k++)
		{
			if(float.IsNaN(splits[k]) || float.IsNaN(parent[k])) continue;
			bool quicker = splits[k] < parent[k] - 0.002f;
			bool shadowed = m.steps[k] > 0 && m.shadowSteps[k] >= ShadowShare * m.steps[k];
			if(m.visionSteps[k] > 0 && quicker)
			{
				brain.trust[k] += Believe * (1f - brain.trust[k]);
				believed++;
			}
			else if(shadowed && !quicker)
			{
				brain.trust[k] = Math.Max(MinTrust, brain.trust[k] * Doubt);
				doubted++;
			}
		}
	}

	public static float MeanTrust(NN brain) { return brain.trust == null || brain.trust.Length == 0 ? 1f : brain.trust.Average(); }

	// How much the brain's first layer listens to the myth's inputs: the mean size of
	// their weights (0 when it ignores them).
	public static float Faith(NN brain)
	{
		float[,] w = brain.layers[0].weights;
		int first = Sensors.InputCount - Count;
		float sum = 0;
		int n = 0;
		for(int i = 0; i < w.GetLength(0); i++)
			for(int j = first; j < Sensors.InputCount && j < w.GetLength(1); j++) { sum += Math.Abs(w[i, j]); n++; }
		return n > 0 ? sum / n : 0;
	}

	// A fingerprint of a trust list, so the repeat check can tell when car 1 sees the
	// myth differently from its last run.
	public static float Key(float[] trust) { return trust == null ? -1f : trust.Select((t, i) => t * (i + 1)).Sum(); }

	// One car's run with the myth: call See every step for the three inputs.
	public class Run
	{
		readonly Route line, route;
		readonly float[] trust;
		readonly Mode mode;
		int seg = -1;
		float visionLeft, shadowFor, lastTime = -1;
		bool beenFar;
		readonly HashSet<int> sparksUsed = new HashSet<int>();

		public int visions, sparks;
		public readonly int[] steps, shadowSteps, visionSteps;   // per section
		public readonly float trustKey;

		public Run(Route line, Route route, float[] trust, Mode mode)
		{
			this.line = line;
			this.route = route;
			this.trust = trust;
			this.mode = mode;
			int n = Sections(route);
			steps = new int[n];
			shadowSteps = new int[n];
			visionSteps = new int[n];
			trustKey = Key(trust);
		}

		public int TotalSteps { get { return steps.Sum(); } }
		public int TotalShadow { get { return shadowSteps.Sum(); } }
		public int TotalVision { get { return visionSteps.Sum(); } }

		// The myth's three inputs at this step (all 0 without a vision). s is where the
		// car is along route.txt; (x, y) and the forward and right vectors as for Sensors.
		public float[] See(float time, float s, float x, float y, float fwdX, float fwdY, float rightX, float rightY)
		{
			float[] v = new float[Count];
			if(mode == Mode.Off) return v;
			float dt = lastTime < 0 ? 0 : Math.Max(0, time - lastTime);
			lastTime = time;
			int k = SectionOf(s, steps.Length);
			steps[k]++;

			float qx, qy;
			float along = line.Locate(x, y, ref seg, out qx, out qy);
			float dist = Route.Dist(x, y, qx, qy);

			bool inShadow = false;
			if(mode == Mode.Normal)
			{
				if(time > StartGrace && dist < ShadowRadius) shadowFor += dt;
				else shadowFor = 0;
				inShadow = shadowFor > ShadowTime;
				if(inShadow)
				{
					shadowSteps[k]++;
					visionLeft = 0;
				}
				else
				{
					if(dist >= FarRadius) beenFar = true;
					if(beenFar && dist < NearRadius) { beenFar = false; Start(); visions++; }
					int stretch = (int)Math.Floor(s / 10f);
					if(IsSpark(s) && sparksUsed.Add(stretch)) { Start(); visions++; sparks++; }
				}
				visionLeft -= dt;
				if(visionLeft <= 0) return v;
			}
			visionSteps[k]++;

			float clarity = mode == Mode.Always ? 1f : trust[k];
			float px, py;
			line.PointAt(along + SeeAhead, out px, out py);
			float dx = px - x, dy = py - y;
			float ahead = dx * fwdX + dy * fwdY, side = dx * rightX + dy * rightY;
			float off = (qx - x) * rightX + (qy - y) * rightY;
			v[0] = clarity;
			v[1] = clarity * (float)(Math.Atan2(side, ahead) / Math.PI);
			v[2] = clarity * Math.Max(-3f, Math.Min(3f, off / Sensors.OffsetScale));
			return v;
		}

		void Start() { visionLeft = VisionTime; }
	}

	// One line for the log about a generation and the myth.
	public static string Summary(GameTrainer.Result[] results, IList<NN> kept, int believed, int doubted)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		Run[] runs = results.Where(r => r.myth != null).Select(r => r.myth).ToArray();
		if(runs.Length == 0) return "myth: off";
		float visions = (float)runs.Average(m => m.visions);
		float shadow = 100f * runs.Sum(m => m.TotalShadow) / Math.Max(1, runs.Sum(m => m.TotalSteps));
		float[] trusts = kept.Select(MeanTrust).ToArray();
		return string.Format(inv, "myth: {0:0.0} visions a car, {1:0}% of the time in its shadow; {2} sections believed more, {3} less; the kept brains' trust {4:0.00} ({5:0.00} to {6:0.00})",
			visions, shadow, believed, doubted, trusts.Average(), trusts.Min(), trusts.Max());
	}
}
