using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

// A world record run, kept in a folder for its track: tracks/<map name>/.
//   wr.Replay.Gbx   the replay it came from
//   wr.txt          who, the time, checkpoint times, then "t x y z" every 0.1 s to the finish
//   wr_line.txt     the same path as a racing line, in route.txt's format
// The folder is the same one as the track's route and saved brains (see Tracks.cs), so
// recording the map under its own name (--game record A02-Race) puts both together.
// Training compares each generation's best with the record (and the show window each
// of its runs), if the record starts and finishes where the track's route.txt does.
public class WorldRecord
{
	public const string RunFile = "wr.txt", LineFile = "wr_line.txt", ReplayFile = "wr.Replay.Gbx";
	public const float Section = 250f;   // meters of route.txt per section in the comparison

	public string folder = "", map = "", player = "";
	public float time;                                   // seconds
	public List<float> checkpoints = new List<float>();  // seconds; the last one is the finish
	public List<float> t = new List<float>(), x = new List<float>(), y = new List<float>(), z = new List<float>();

	// --game wr <replay>: reads a replay and puts it in its track's folder.
	public static void Import(string replayPath)
	{
		WorldRecord wr = Read(replayPath);
		string name = SafeName(wr.map);
		wr.folder = Tracks.PathOf(name);
		string runPath = Path.Combine(wr.folder, RunFile);
		if(File.Exists(runPath))
		{
			WorldRecord old = Load(wr.folder);
			if(old != null && old.time < wr.time)
			{
				Console.WriteLine("{0} already has a faster record ({1:0.000}s by {2}); keeping it", wr.folder, old.time, old.player);
				return;
			}
		}
		Directory.CreateDirectory(wr.folder);
		File.Copy(replayPath, Path.Combine(wr.folder, ReplayFile), true);
		wr.Save(runPath);
		Route line = wr.Line();
		line.Save(Path.Combine(wr.folder, LineFile));

		CultureInfo inv = CultureInfo.InvariantCulture;
		Console.WriteLine("{0}: {1} by {2}, checkpoints at {3}", wr.map, wr.time.ToString("0.000", inv) + "s", wr.player,
			string.Join(", ", wr.checkpoints.Select(c => c.ToString("0.00", inv) + "s")));
		Console.WriteLine("{0} samples, a {1:0} m line, saved to {2}", wr.t.Count, line.length, Path.GetFullPath(wr.folder));
		TrackBlocks.Import(replayPath, wr.folder);   // the map inside the replay
		string routeFile = Tracks.Route(wr.folder);
		if(File.Exists(routeFile))
		{
			Route route = Route.Load(routeFile);
			Console.WriteLine(wr.Matches(route)
				? "it matches the track's route.txt: training on " + name + " will compare with it"
				: "it does not start and finish where the track's route.txt does, so training won't compare with it");
			wr.Strays(route);
		}
		else
			Console.WriteLine("record your line into the same folder with: dotnet run -- --game record " + name
				+ "\nor make it from a slower replay of the map with: dotnet run -- --game route <file.Replay.Gbx>");
	}

	// --game route <replay>: makes the track's route.txt, the line the brains steer by,
	// from a replay instead of a drive of your own (any finished run of the map; it
	// needn't be fast). It replaces the route that is there.
	public static void ImportRoute(string replayPath)
	{
		WorldRecord run = Read(replayPath);
		string name = SafeName(run.map);
		string folder = Tracks.PathOf(name);
		Directory.CreateDirectory(folder);
		string routeFile = Tracks.Route(folder);
		bool replacing = File.Exists(routeFile);
		Route line = run.Line();
		line.Save(routeFile);

		CultureInfo inv = CultureInfo.InvariantCulture;
		Console.WriteLine("{0}: {1} by {2}, a {3:0} m line with {4} checkpoints, saved as {5}{6}", run.map,
			run.time.ToString("0.000", inv) + "s", run.player, line.length, line.checkpoints.Count,
			Path.GetFullPath(routeFile), replacing ? " (replacing the route that was there)" : "");
		if(!File.Exists(Path.Combine(folder, TrackBlocks.FileName))) TrackBlocks.Import(replayPath, folder);
		WorldRecord wr = Load(folder);
		if(wr == null)
		{
			Console.WriteLine("the track has no world record yet; import one with: dotnet run -- --game wr <file.Replay.Gbx>");
			return;
		}
		Console.WriteLine(wr.Matches(line)
			? "the track's record (" + wr.time.ToString("0.000", inv) + "s by " + wr.player + ") starts and finishes where it does: training will compare with it"
			: "the track's record does not start and finish where this line does, so training won't compare with it");
		wr.Strays(line);
	}

	// Says how far this record's path gets from a line, and where: a run ends once the
	// car is GameTrainer.MaxOffRoute from the line it is graded along, so a record that
	// leaves the line by more than that takes a way no car can drive to the finish.
	const float LeashMeters = GameTrainer.MaxOffRoute;
	public void Strays(Route line)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		float worst = 0f, worstAt = 0f, worstTime = 0f, beyondFrom = -1f, beyondTo = -1f;
		for(int i = 0; i < t.Count; i++)
		{
			int seg = -1;
			float qx, qy;
			float s = line.Locate(x[i], z[i], ref seg, out qx, out qy);
			float d = Route.Dist(x[i], z[i], qx, qy);
			if(d > worst) { worst = d; worstAt = s; worstTime = t[i]; }
			if(d > LeashMeters)
			{
				if(beyondFrom < 0) beyondFrom = t[i];
				beyondTo = t[i];
			}
		}
		Console.WriteLine("the record's path is at most {0:0} m from the line, {1:0.0}s into the record, near {2:0} m along the line",
			worst, worstTime, worstAt);
		if(beyondFrom >= 0)
			Console.WriteLine("  more than {0:0} m off it from {1} to {2} into the record: runs end there, so training can't take the record's way unless the line does",
				LeashMeters, beyondFrom.ToString("0.0", inv) + "s", beyondTo.ToString("0.0", inv) + "s");
		else
			Console.WriteLine("  within the {0:0} m a run may stray from the line the whole way", LeashMeters);
	}

	// A replay's run: the map, the driver, the time, the checkpoint times, and where the
	// car was at each sample to the finish.
	static WorldRecord Read(string replayPath)
	{
		GbxReplay g = GbxReplay.Read(replayPath);
		WorldRecord wr = new WorldRecord();
		wr.map = GbxReplay.Plain(g.mapName.Length > 0 ? g.mapName : g.mapUid);
		wr.player = GbxReplay.Plain(g.player);
		if(wr.player.Length == 0) wr.player = g.login;
		int finishMs = g.checkpointMs.Count > 0 ? g.checkpointMs[g.checkpointMs.Count - 1] : g.timeMs;
		wr.time = finishMs / 1000f;
		wr.checkpoints = g.checkpointMs.Select(ms => ms / 1000f).ToList();
		float period = g.samplePeriodMs / 1000f;
		for(int i = 0; i < g.positions.Count; i++)
		{
			float ti = i * period;
			wr.t.Add(ti); wr.x.Add(g.positions[i][0]); wr.y.Add(g.positions[i][1]); wr.z.Add(g.positions[i][2]);
			if(ti >= wr.time) break;   // the samples go on past the finish; stop at the first one after it
		}
		if(wr.t[wr.t.Count - 1] < wr.time)
			throw new InvalidDataException("the replay's car stops before its finish time");
		return wr;
	}

	public bool Matches(Route route)
	{
		int last = route.Count - 1, end = t.Count - 1;
		return Route.Dist(x[0], z[0], route.xs[0], route.ys[0]) < 10f
			&& Route.Dist(x[end], z[end], route.xs[last], route.ys[last]) < 30f;
	}

	public static WorldRecord Load(string folder)
	{
		string path = Path.Combine(folder, RunFile);
		if(!File.Exists(path)) return null;
		CultureInfo inv = CultureInfo.InvariantCulture;
		WorldRecord wr = new WorldRecord { folder = folder };
		foreach(string line in File.ReadAllLines(path, Encoding.UTF8))
		{
			int space = line.IndexOf(' ');
			if(space < 0) continue;
			string key = line.Substring(0, space), rest = line.Substring(space + 1);
			switch(key)
			{
				case "map": wr.map = rest; break;
				case "player": wr.player = rest; break;
				case "time": wr.time = float.Parse(rest, inv); break;
				case "cp": wr.checkpoints.Add(float.Parse(rest, inv)); break;
				default:
					string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
					if(p.Length < 4) break;
					wr.t.Add(float.Parse(p[0], inv)); wr.x.Add(float.Parse(p[1], inv));
					wr.y.Add(float.Parse(p[2], inv)); wr.z.Add(float.Parse(p[3], inv));
					break;
			}
		}
		return wr.t.Count > 1 ? wr : null;
	}

	void Save(string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		List<string> lines = new List<string>
		{
			"map " + map,
			"player " + player,
			"time " + time.ToString("0.000", inv),
		};
		lines.AddRange(checkpoints.Select(c => "cp " + c.ToString("0.000", inv)));
		for(int i = 0; i < t.Count; i++)
			lines.Add(string.Format(inv, "{0:0.000} {1:0.###} {2:0.###} {3:0.###}", t[i], x[i], y[i], z[i]));
		File.WriteAllLines(path, lines, new UTF8Encoding(false));
	}

	// The path as a racing line, with its checkpoints.
	public Route Line()
	{
		List<int> passed = t.Select(ti => checkpoints.Count(c => c <= ti + 1e-4f)).ToList();
		return Route.FromDrive(x, z, passed, time);
	}

	// When a run first got to each mark along the route (meters), from its times and
	// positions; NaN for marks it never reached. Positions are filled in between
	// samples so that fast, sparse samples (0.1 s apart) don't skip ahead of the search.
	public static float[] TimesAt(Route route, IList<float> times, IList<float> along, float[] marks)
	{
		float[] result = Enumerable.Repeat(float.NaN, marks.Length).ToArray();
		int m = 0;
		for(int i = 1; i < times.Count && m < marks.Length; i++)
		{
			while(m < marks.Length && along[i] >= marks[m])
			{
				if(along[i - 1] >= marks[m]) { result[m] = times[i - 1]; m++; continue; }
				float k = (marks[m] - along[i - 1]) / Math.Max(1e-4f, along[i] - along[i - 1]);
				result[m] = times[i - 1] + (times[i] - times[i - 1]) * k;
				m++;
			}
		}
		return result;
	}

	// This record's distance along the route at every sample (and between them): one
	// place for the first sample, then AlongSteps for each sample after it, the last of
	// them the sample's own.
	//
	// A record can cut across a part of the route, when the route is someone else's run
	// or the brains' own. It is found again where it joins the route (see
	// Route.LocateRejoining), and over the cut its place along the route is spread
	// evenly over the time the cut took, so the route's marks in between have a time.
	public const int AlongSteps = 5;
	public void Along(Route route, out List<float> times, out List<float> along)
	{
		times = new List<float>(); along = new List<float>();
		int seg = -1;
		float qx, qy, best = float.MinValue;
		int with = 0;   // the last place where the record was still with the route
		for(int i = 0; i < t.Count; i++)
		{
			int a = Math.Max(0, i - 1), b = Math.Min(t.Count - 1, a + 1);
			float hx = x[b] - x[a], hz = z[b] - z[a];   // the way it is going
			for(int k = i == 0 ? AlongSteps : 1; k <= AlongSteps; k++)
			{
				float f = k / (float)AlongSteps;
				float px = x[a] + (x[i] - x[a]) * f, pz = z[a] + (z[i] - z[a]) * f;
				bool rejoined;
				float s = route.LocateRejoining(px, pz, hx, hz, ref seg, out qx, out qy, out rejoined);
				best = Math.Max(best, s);   // only forward: a corner can bring the line back near itself
				times.Add(t[a] + (t[i] - t[a]) * f);
				along.Add(best);

				int now = along.Count - 1;
				if(rejoined)
					for(int j = with + 1; j < now; j++)
						along[j] = along[with] + (best - along[with]) * (times[j] - times[with]) / Math.Max(1e-4f, times[now] - times[with]);
				if(Route.Dist(px, pz, qx, qy) <= Route.Lost) with = now;
			}
		}
	}

	// The marks the comparison uses: every Section meters of the route, then its end.
	public static float[] Marks(Route route)
	{
		List<float> marks = new List<float>();
		for(float s = Section; s < route.length - Section / 2; s += Section) marks.Add(s);
		return marks.ToArray();
	}

	// One line comparing a run with this record, section by section, e.g.
	// "vs WR 23.780s (Rollin ¬ Law): +0.890s   per 250 m: +0.04 +0.11 ...   most lost: 750-1000 m (+0.31s)"
	// finishTime is the run's time if it finished, otherwise NaN.
	public string Compare(Route route, IList<float> runTimes, IList<float> runAlong, float finishTime)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		float[] marks = Marks(route);
		List<float> wrTimes, wrAlong;
		Along(route, out wrTimes, out wrAlong);
		float[] mine = TimesAt(route, runTimes, runAlong, marks);
		float[] theirs = TimesAt(route, wrTimes, wrAlong, marks);

		// Section start and end times; the last section ends at the finish.
		List<float> a = new List<float> { 0 }, b = new List<float> { 0 };
		for(int i = 0; i < marks.Length; i++) { a.Add(mine[i]); b.Add(theirs[i]); }
		a.Add(finishTime); b.Add(time);

		List<string> parts = new List<string>();
		float worst = float.MinValue;
		int worstAt = -1;
		for(int i = 1; i < a.Count; i++)
		{
			if(float.IsNaN(a[i]) || float.IsNaN(b[i])) break;
			float lost = (a[i] - a[i - 1]) - (b[i] - b[i - 1]);
			parts.Add(lost.ToString("+0.00;-0.00", inv));
			if(lost > worst) { worst = lost; worstAt = i; }
		}
		string head = "vs WR " + time.ToString("0.000", inv) + "s (" + player + "): "
			+ (float.IsNaN(finishTime) ? "did not finish" : (finishTime - time).ToString("+0.000;-0.000", inv) + "s");
		if(parts.Count == 0) return head;
		float from = worstAt == 1 ? 0 : marks[worstAt - 2];
		string to = worstAt - 1 < marks.Length ? marks[worstAt - 1].ToString("0", inv) + " m" : "the finish";
		return head + "   per " + Section.ToString("0", inv) + " m: " + string.Join(" ", parts)
			+ "   most lost: " + from.ToString("0", inv) + " m to " + to + " (" + worst.ToString("+0.00;-0.00", inv) + "s)";
	}

	static string SafeName(string name)
	{
		string s = new string(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
		return s.Length > 0 ? s : "track";
	}
}
