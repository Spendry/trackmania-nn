using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// What a car remembers about its own run: its speed at every step, how far along the
// line it was, and when it last braked. The network itself has no memory, so these are
// handed to it as inputs (see Sensors).
public class DriveMemory
{
	private readonly List<float> times = new List<float>();
	public readonly List<float> along = new List<float>();    // position along the line (route units)
	public readonly List<float> speeds = new List<float>();   // m/s
	public float lastBrake = float.NegativeInfinity;           // time of the last step with the brake on
	// What the network saw and answered at each step (its inputs and outputs), for the
	// judge and for sizing mutations (see Judge.cs and Sizing.cs). Null where not kept.
	public readonly List<float[]> saw = new List<float[]>();
	public readonly List<float[]> answered = new List<float[]>();

	public IList<float> Times { get { return times; } }        // race time of each step, seconds

	public void Record(float time, float alongLine, float speed, bool braking, float[] inputs = null, float[] outputs = null)
	{
		times.Add(time);
		along.Add(alongLine);
		speeds.Add(speed);
		saw.Add(inputs);
		answered.Add(outputs);
		if(braking) lastBrake = time;
	}

	// The speed at an earlier time. Before the start the car was standing still.
	public float SpeedAt(float time)
	{
		if(times.Count == 0 || time < times[0]) return 0f;
		int lo = 0, hi = times.Count - 1;
		if(time >= times[hi]) return speeds[hi];
		while(hi - lo > 1)
		{
			int mid = (lo + hi) / 2;
			if(times[mid] <= time) lo = mid; else hi = mid;
		}
		float k = (time - times[lo]) / Math.Max(1e-6f, times[hi] - times[lo]);
		return speeds[lo] + (speeds[hi] - speeds[lo]) * k;
	}
}

// The speed the best run had at each point along the line, in bins of a fixed length.
public class SpeedProfile
{
	public readonly float binSize;
	public readonly float[] speeds;
	public float lapTime;   // the run's finish time in seconds, 0 if it didn't finish

	public SpeedProfile(float binSize, float[] speeds)
	{
		this.binSize = binSize;
		this.speeds = speeds;
	}

	// Each bin takes the speed the run had when it first reached that bin. Bins it
	// skipped (or never reached) take the speed of the bin before.
	public static SpeedProfile FromRun(DriveMemory run, float binSize)
	{
		if(run == null || run.along.Count == 0) return null;
		float maxAlong = run.along.Max();
		if(maxAlong <= 0) return null;
		int bins = (int)(maxAlong / binSize) + 1;
		float[] s = new float[bins];
		bool[] set = new bool[bins];
		for(int i = 0; i < run.along.Count; i++)
		{
			int b = (int)(run.along[i] / binSize);
			if(b < 0 || b >= bins || set[b]) continue;
			s[b] = run.speeds[i];
			set[b] = true;
		}
		for(int b = 1; b < bins; b++) if(!set[b]) s[b] = s[b - 1];
		return new SpeedProfile(binSize, s);
	}

	// The best run's speed at this point; past its end, its last speed.
	public float At(float alongLine)
	{
		int b = (int)(alongLine / binSize);
		return speeds[Math.Max(0, Math.Min(speeds.Length - 1, b))];
	}

	// File: "bin <size>", "length <route length>", "time <finish time>", then one speed per line.
	// The speeds are written whole, not rounded: they are one of the brain's inputs, and a
	// brain driven again with rounded ones drives a little differently, which on a rough
	// track can be the difference between a finish and a crash.
	public void Save(string path, float routeLength)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		File.WriteAllLines(path, new[] { "bin " + binSize.ToString("R", inv), "length " + routeLength.ToString("0.#", inv),
			"time " + lapTime.ToString("0.###", inv) }
			.Concat(speeds.Select(v => v.ToString("R", inv))));
	}

	// Null if the file is missing or was made for a route of another length.
	public static SpeedProfile Load(string path, float routeLength)
	{
		if(!File.Exists(path)) return null;
		CultureInfo inv = CultureInfo.InvariantCulture;
		string[] lines = File.ReadAllLines(path);
		if(lines.Length < 4 || !lines[0].StartsWith("bin ") || !lines[1].StartsWith("length ") || !lines[2].StartsWith("time ")) return null;
		float bin = float.Parse(lines[0].Substring(4), inv);
		float length = float.Parse(lines[1].Substring(7), inv);
		if(Math.Abs(length - routeLength) > 1f) return null;
		SpeedProfile p = new SpeedProfile(bin, lines.Skip(3).Where(l => l.Trim().Length > 0).Select(l => float.Parse(l, inv)).ToArray());
		p.lapTime = float.Parse(lines[2].Substring(5), inv);
		return p;
	}
}
