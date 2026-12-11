using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// The fastest different lines through a track, kept in tracks/<map>/top_lines.txt.
// A run joins them when it finishes within Window of the fastest finish driven in
// training and its line is different from every kept line (DistinctGap meters apart
// somewhere), or when it beats the kept line it matches. At most MaxLines are kept.
// The band (see Band) is the part of the track these lines use.
public class TopLines
{
	public const string FileName = "top_lines.txt";
	public const int MaxLines = 10;
	public const float Window = 0.05f;       // kept lines finish within 5% of the fastest finish driven in training
	public const float DistinctGap = 3f;     // meters apart somewhere to count as a different line
	public const float BinSize = 2f;         // meters along route.txt per step of a profile

	public class Line
	{
		public float time;
		public Route path;        // a point every 2 m of the drive
		public float[] profile;   // how far it was across route.txt every BinSize meters (see Band.Across)
	}

	public List<Line> lines = new List<Line>();   // fastest first
	// The fastest finish driven in training on this track: the track's best time when
	// training starts, then every finish offered. It is the bar the lines are held to.
	public float driven = float.MaxValue;
	readonly Route route;
	readonly string file;

	TopLines(Route route, string file)
	{
		this.route = route;
		this.file = file;
	}

	public static string FileFor(string folder) { return Path.Combine(folder, FileName); }

	// The track's kept lines (none if it has no top_lines.txt yet).
	public static TopLines Load(string folder, Route route)
	{
		TopLines t = new TopLines(route, FileFor(folder));
		if(!File.Exists(t.file)) return t;
		CultureInfo inv = CultureInfo.InvariantCulture;
		float time = 0;
		List<float> xs = null, zs = null;
		foreach(string text in File.ReadAllLines(t.file).Concat(new[] { "line 0" }))
		{
			string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			if(parts.Length < 2) continue;
			if(parts[0] == "line")
			{
				if(xs != null && xs.Count >= 2) t.lines.Add(t.Make(time, new Route(xs, zs, false)));
				time = float.Parse(parts[1], inv);
				xs = new List<float>();
				zs = new List<float>();
				continue;
			}
			if(xs == null) continue;
			xs.Add(float.Parse(parts[0], inv));
			zs.Add(float.Parse(parts[1], inv));
		}
		t.lines = t.lines.OrderBy(l => l.time).ToList();
		return t;
	}

	// File format: "line <seconds>", then one "x z" pair per point; again for each line.
	public void Save()
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		List<string> text = new List<string>();
		foreach(Line l in lines)
		{
			text.Add("line " + l.time.ToString("0.000", inv));
			for(int i = 0; i < l.path.Count; i++)
				text.Add(l.path.xs[i].ToString("0.##", inv) + " " + l.path.ys[i].ToString("0.##", inv));
		}
		File.WriteAllLines(file, text);
	}

	Line Make(float time, Route path)
	{
		return new Line { time = time, path = path, profile = Profile(path) };
	}

	// Offers a finished run's line (from Route.FromDrive). True if the kept lines changed.
	//
	// The bar is the fastest finish driven in training, not the fastest kept line. A
	// track's lines start from its route.txt, which can be a person's run or a record's
	// replay, far faster than the brains' first finishes. Held to that, none of their
	// lines would be kept until one came within Window of it, and the band would have
	// no width until then. The route's own line is kept like any other: while it is
	// faster than the bar, or within Window of it.
	public bool Offer(float time, Route path)
	{
		if(time <= 0 || path.Count < 10) return false;
		float[] profile = Profile(path);
		if(!IsRoutes(time, profile)) driven = Math.Min(driven, time);
		if(time > Bar(time) * (1 + Window)) return false;
		List<Line> same = lines.Where(l => Apart(l.profile, profile) < DistinctGap).ToList();
		if(same.Any(l => l.time <= time)) return false;   // a kept line like it is as fast

		Line added = new Line { time = time, path = path, profile = profile };
		lines.RemoveAll(same.Contains);
		lines.Add(added);
		lines = lines.OrderBy(l => l.time).ToList();
		float cutoff = Bar(time) * (1 + Window);
		lines.RemoveAll(l => l.time > cutoff);
		if(lines.Count > MaxLines) lines.RemoveRange(MaxLines, lines.Count - MaxLines);
		return lines.Contains(added);
	}

	// The time the lines are held to: the fastest finish driven in training (a kept line
	// that isn't the route's own was one too). Before there is one, the fastest line.
	float Bar(float offered)
	{
		float own = Math.Min(driven, lines.Where(l => !IsRoutes(l.time, l.profile)).Select(l => l.time).DefaultIfEmpty(float.MaxValue).Min());
		if(own < float.MaxValue) return own;
		return lines.Count > 0 ? Math.Min(lines[0].time, offered) : offered;
	}

	// Whether a line is route.txt's own: it has the route's time and is nowhere off it.
	bool IsRoutes(float time, float[] profile)
	{
		return route.lapTime > 0 && Math.Abs(time - route.lapTime) < 0.002f && profile.All(p => Math.Abs(p) < 0.5f);
	}

	// The band these lines make; null if there are none.
	public Band MakeBand()
	{
		if(lines.Count == 0) return null;
		int bins = lines[0].profile.Length;
		float[] lo = new float[bins], hi = new float[bins];
		for(int b = 0; b < bins; b++)
		{
			lo[b] = lines.Min(l => l.profile[b]);
			hi[b] = lines.Max(l => l.profile[b]);
		}
		return new Band(lo, hi, BinSize, lines.Count, lines[0].time, lines[lines.Count - 1].time);
	}

	// How far across route.txt a line runs, every BinSize meters along it. The
	// nearest point on route.txt is found the way a car's is while it drives (a
	// search near the last one), so the band matches what the car sees. Steps the
	// line skipped take the value before them.
	float[] Profile(Route path)
	{
		int bins = (int)(route.length / BinSize) + 1;
		float[] p = new float[bins];
		for(int b = 0; b < bins; b++) p[b] = float.NaN;
		int seg = -1;
		for(int i = 0; i < path.Count; i++)
		{
			float qx, qy;
			float s = route.Locate(path.xs[i], path.ys[i], ref seg, out qx, out qy);
			p[Band.BinOf(s, BinSize, bins)] = Band.Across(route, s, qx, qy, path.xs[i], path.ys[i]);
		}
		float lastKnown = float.NaN;
		for(int b = 0; b < bins; b++)
		{
			if(float.IsNaN(p[b])) p[b] = lastKnown;
			else lastKnown = p[b];
		}
		float first = p.FirstOrDefault(v => !float.IsNaN(v));
		for(int b = 0; b < bins && float.IsNaN(p[b]); b++) p[b] = first;
		return p;
	}

	// The farthest two profiles are apart, in meters.
	static float Apart(float[] a, float[] b)
	{
		float most = 0;
		for(int i = 0; i < Math.Min(a.Length, b.Length); i++) most = Math.Max(most, Math.Abs(a[i] - b[i]));
		return most;
	}
}

// The band: at every BinSize meters along route.txt, how far across it the kept
// lines go, from the farthest one way (lo) to the farthest the other (hi). Two of
// the brain's inputs are the distance to each edge, and an explorer is a car that
// left it (see Game.PickExplorers).
public class Band
{
	public readonly float[] lo, hi;
	public readonly float binSize;
	public readonly int lineCount;
	public readonly float fastest, slowest;

	public Band(float[] lo, float[] hi, float binSize, int lineCount, float fastest, float slowest)
	{
		this.lo = lo;
		this.hi = hi;
		this.binSize = binSize;
		this.lineCount = lineCount;
		this.fastest = fastest;
		this.slowest = slowest;
	}

	public static Band Load(string folder, Route route)
	{
		return TopLines.Load(folder, route).MakeBand();
	}

	// A band on its own, as a saved brain drove with it (see TrackHistory): "band none"
	// for no band, or "band <binSize> <lines> <fastest> <slowest>" and then "lo hi" per bin.
	public static void SaveFile(Band b, string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		if(b == null) { File.WriteAllText(path, "band none\n"); return; }
		List<string> text = new List<string> { string.Format(inv, "band {0} {1} {2:0.000} {3:0.000}", b.binSize, b.lineCount, b.fastest, b.slowest) };
		for(int i = 0; i < b.lo.Length; i++) text.Add(b.lo[i].ToString("R", inv) + " " + b.hi[i].ToString("R", inv));
		File.WriteAllLines(path, text);
	}

	// The band in a file from SaveFile; null for "band none".
	public static Band LoadFile(string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		string[] lines = File.ReadAllLines(path);
		string[] h = lines.Length > 0 ? lines[0].Split(' ') : new string[0];
		if(h.Length < 5 || h[0] != "band") return null;
		List<float> lo = new List<float>(), hi = new List<float>();
		foreach(string line in lines.Skip(1))
		{
			string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			if(p.Length < 2) continue;
			lo.Add(float.Parse(p[0], inv));
			hi.Add(float.Parse(p[1], inv));
		}
		return new Band(lo.ToArray(), hi.ToArray(), float.Parse(h[1], inv), int.Parse(h[2], inv), float.Parse(h[3], inv), float.Parse(h[4], inv));
	}

	public static int BinOf(float s, float binSize, int bins)
	{
		return Math.Max(0, Math.Min(bins - 1, (int)(s / binSize)));
	}

	// How far (x, y) is across the route at s, where (qx, qy) is the nearest point
	// on it: positive toward (-ty, tx), where t is the way the route runs.
	public static float Across(Route route, float s, float qx, float qy, float x, float y)
	{
		float ax, ay, bx, by;
		route.PointAt(s - 1f, out ax, out ay);
		route.PointAt(s + 1f, out bx, out by);
		float tx = bx - ax, ty = by - ay;
		float len = (float)Math.Sqrt(tx * tx + ty * ty);
		if(len < 1e-6f) return 0;
		return ((x - qx) * -ty + (y - qy) * tx) / len;
	}

	// The room the car has to each edge of the band, in meters: positive while it
	// is inside, negative once it is past that edge. right and left are the car's,
	// for a car pointing the way the route runs.
	public void Room(Route route, float s, float qx, float qy, float x, float y,
		float fwdX, float fwdY, float rightX, float rightY, out float right, out float left)
	{
		float u = Across(route, s, qx, qy, x, y);
		int b = BinOf(s, binSize, lo.Length);
		float toHi = hi[b] - u, toLo = u - lo[b];
		// The car's right is a quarter turn from its forward, one way or the other
		// (the calibrated side); positive Across is the same quarter turn the +1 way.
		bool hiIsRight = fwdX * rightY - fwdY * rightX > 0;
		right = hiIsRight ? toHi : toLo;
		left = hiIsRight ? toLo : toHi;
	}

	// The farthest a run went outside the band, in meters, and where along the route.
	// Checked every 5th position (every 100 ms in the game).
	public float Outside(Route route, IList<float> xs, IList<float> zs, out float at)
	{
		at = 0;
		float worst = 0;
		int seg = -1;
		for(int k = 0; k < xs.Count; k += 5)
		{
			float qx, qy;
			float s = route.Locate(xs[k], zs[k], ref seg, out qx, out qy);
			float u = Across(route, s, qx, qy, xs[k], zs[k]);
			int b = BinOf(s, binSize, lo.Length);
			float outside = Math.Max(u - hi[b], lo[b] - u);
			if(outside > worst) { worst = outside; at = s; }
		}
		return worst;
	}

	// One line for the log: how many lines, their times, and where the band is widest.
	public string Summary()
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		int widest = 0;
		for(int b = 1; b < lo.Length; b++) if(hi[b] - lo[b] > hi[widest] - lo[widest]) widest = b;
		return string.Format(inv, "band: {0} line{1}, {2:0.000}s{3}; widest {4:0.0} m at {5:0} m along the route",
			lineCount, lineCount == 1 ? "" : "s", fastest, lineCount > 1 ? " to " + slowest.ToString("0.000", inv) + "s" : "",
			hi[widest] - lo[widest], widest * binSize);
	}
}
