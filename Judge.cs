using System;
using System.Collections.Generic;
using System.Linq;

// When a run first reached each point along the line: one time for every bin of line.
public class Pace
{
	public readonly float binSize;
	public readonly float[] times;   // times[b]: when the run first got b * binSize along the line

	public Pace(float binSize, float[] times)
	{
		this.binSize = binSize;
		this.times = times;
	}

	// How far along the line the run got (to the last whole bin).
	public float Reached { get { return (times.Length - 1) * binSize; } }

	// From a run's steps: the time and the distance along the line at each one. A bin's
	// time is worked out between the two steps the car crossed it in. Null for a run
	// that never got anywhere.
	public static Pace FromRun(IList<float> times, IList<float> along, float binSize)
	{
		if(times == null || times.Count == 0) return null;
		List<float> t = new List<float>();
		float far = along[0], farTime = times[0];
		while(t.Count * binSize <= far) t.Add(farTime);
		for(int i = 1; i < times.Count; i++)
		{
			if(along[i] <= far) continue;
			while(t.Count * binSize <= along[i])
			{
				float k = (t.Count * binSize - far) / (along[i] - far);
				t.Add(farTime + (times[i] - farTime) * k);
			}
			far = along[i];
			farTime = times[i];
		}
		return t.Count < 2 ? null : new Pace(binSize, t.ToArray());
	}

	// From a run's speeds along the line (see SpeedProfile): each bin takes its length
	// over the speed the run had there. Close to the run's real times, and it can be
	// made from a saved best_speeds.txt.
	public static Pace FromSpeeds(SpeedProfile profile)
	{
		float[] t = new float[profile.speeds.Length + 1];
		for(int b = 0; b < profile.speeds.Length; b++) t[b + 1] = t[b] + profile.binSize / Math.Max(1f, profile.speeds[b]);
		return new Pace(profile.binSize, t);
	}

	// When the run got this far along the line; past its end, its last time.
	public float TimeAt(float alongLine)
	{
		float b = Math.Max(0f, Math.Min(times.Length - 1, alongLine / binSize));
		int i = Math.Min(times.Length - 2, (int)b);
		return times[i] + (times[i + 1] - times[i]) * (b - i);
	}
}

// The judge. It isn't a network and it doesn't drive. It looks back over a run and
// says, for each moment, whether the driving from there cost time: how long the car
// took over the next stretch of line, against how long a reference run took over the
// same stretch. The reference is a faster run: the world record (the myth) when the
// track has one, or else the best run so far.
//
// Time over a stretch of line covers both things a moment can get wrong. A car that
// is slower than the reference takes longer over the stretch, and so does one that is
// as fast but further from the line, since it drives a longer way round.
//
// The judge then marks the moments that lost the most. Sized mutation (Sizing.cs)
// reads the marks: the weights that were working at the marked moments are the ones
// it changes most, and the weights that were working where the run went well are the
// ones it changes least.
public static class Judge
{
	public static float AheadMeters = 50f;  // each moment is judged over the next 50 m of line
	public const float WorstShare = 0.25f;  // it marks the quarter of the run's moments that lost the most
	public const float MarkedKeep = 0.1f;   // how much a marked moment counts toward keeping the driving as it is
	public const float Tolerance = 0.02f;   // seconds: losing less than this over the stretch isn't marked

	// Seconds each step of a run lost against the reference over the stretch of line
	// ahead of it (negative: gained). ahead and binSize are in the run's own units of
	// line. A run that ended before the finish lost without limit over its last
	// stretch: those steps get PositiveInfinity. With no reference, or past the
	// reference's end, a step gets 0: there is nothing to judge it by.
	public static float[] Lost(DriveMemory run, bool finished, Pace reference, float ahead, float binSize)
	{
		IList<float> times = run.Times;
		float[] lost = new float[times.Count];
		Pace own = Pace.FromRun(times, run.along, binSize);
		float reached = run.along.Count > 0 ? run.along.Max() : 0f;
		for(int t = 0; t < lost.Length; t++)
		{
			float from = run.along[t], to = from + ahead;
			if(to > reached)
			{
				if(!finished) { lost[t] = float.PositiveInfinity; continue; }
				to = reached;
			}
			if(own == null || reference == null || to > reference.Reached || to - from < binSize) continue;
			lost[t] = (own.TimeAt(to) - times[t]) - (reference.TimeAt(to) - reference.TimeAt(from));
		}
		return lost;
	}

	// How much each step counts toward keeping the driving as it is: MarkedKeep for the
	// marked steps, 1 for the rest. Marked are the steps before a run ended short, then
	// the steps that lost the most, until WorstShare of the run is marked. A step that
	// lost less than Tolerance is never marked.
	public static float[] Keep(float[] lost)
	{
		float[] keep = Enumerable.Repeat(1f, lost.Length).ToArray();
		int marked = 0;
		for(int t = 0; t < lost.Length; t++)
		{
			if(float.IsPositiveInfinity(lost[t])) { keep[t] = MarkedKeep; marked++; }
		}
		int most = (int)(lost.Length * WorstShare);
		foreach(int t in Enumerable.Range(0, lost.Length).Where(t => !float.IsPositiveInfinity(lost[t]) && lost[t] > Tolerance)
			.OrderByDescending(t => lost[t]))
		{
			if(marked >= most) break;
			keep[t] = MarkedKeep;
			marked++;
		}
		return keep;
	}
}
