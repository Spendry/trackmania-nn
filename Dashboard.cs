using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;

// The live dashboard: training serves dashboard.html at http://localhost:8600 (see
// --dashboard-port), and the page asks for new data every second. It shows each
// generation's times, the cars of the generation running now, the track with its
// band and lines, where the best run gains or loses time on the world record, and
// everything training prints.
// Each generation is also added to tracks/<map>/stats.jsonl, so the charts keep
// the track's history when training starts again.
public class Dashboard
{
	public const int DefaultPort = 8600;
	public const string PageFile = "dashboard.html";
	public const string StatsFile = "stats.jsonl";
	const int MaxEvents = 400;
	const float Mark = 2f;        // meters between the points of the along-the-route charts

	readonly object gate = new object();
	readonly HttpListener listener = new HttpListener();
	readonly string statsPath, trackName;
	readonly List<string> gens = new List<string>();     // one JSON object per generation
	readonly List<string> events = new List<string>();   // the newest MaxEvents printed lines
	int eventCount;
	readonly Dictionary<int, string> cars = new Dictionary<int, string>();
	int liveGen, liveCars;
	string geo = "{}";
	int geoVersion;
	string board = "null";   // the map's TMNF-Exchange leaderboard (see Leaderboard.cs)
	int boardVersion;
	readonly string info;
	float[] wrTimes;              // the world record's time at each mark, if there is one
	List<float[]> wrLine;         // and its path
	object[] wrSpeeds;            // and its speed at each mark, km/h
	object blockShapes;           // the map's blocks, for the map (see Blocks.cs), or null
	public string Url { get; private set; }

	static readonly CultureInfo inv = CultureInfo.InvariantCulture;

	Dashboard(string folder, Route route, WorldRecord record)
	{
		trackName = Tracks.Name(folder);
		statsPath = Path.Combine(folder, StatsFile);
		if(File.Exists(statsPath))
			gens.AddRange(File.ReadAllLines(statsPath).Where(l => l.StartsWith("{")));
		info = Json(new Dictionary<string, object>
		{
			["track"] = trackName,
			["length"] = R(route.length),
			["checkpoints"] = route.checkpoints.Select(R).ToArray(),
			["wr"] = record == null ? null : new Dictionary<string, object> { ["time"] = R(record.time), ["player"] = record.player },
			// your own run, the one recorded into route.txt
			["yours"] = route.lapTime > 0 ? (object)R(route.lapTime) : null,
		});
		TrackBlocks blocks = TrackBlocks.ForTrack(folder);
		if(blocks != null) blockShapes = BlockShapes(blocks);
		if(record != null)
		{
			List<float> t, a;
			record.Along(route, out t, out a);
			wrTimes = WorldRecord.TimesAt(route, t, a, Marks(route));
			wrLine = Points(record.x, record.z, 1);
			// its speed between samples (0.1 s apart), at the point along the route it had reached
			List<float> along = new List<float>(), speed = new List<float>();
			for(int i = 1; i < record.t.Count; i++)
			{
				float dx = record.x[i] - record.x[i - 1], dy = record.y[i] - record.y[i - 1], dz = record.z[i] - record.z[i - 1];
				float dt = record.t[i] - record.t[i - 1];
				if(dt <= 0) continue;
				along.Add(a[WorldRecord.AlongSteps * i]);
				speed.Add((float)Math.Sqrt(dx * dx + dy * dy + dz * dz) / dt);
			}
			wrSpeeds = SpeedsAt(along, speed, Marks(route));
		}
	}

	// Starts the dashboard on this port; null (training goes on without it) if the
	// port can't be opened.
	public static Dashboard Start(int port, string folder, Route route, WorldRecord record)
	{
		Dashboard d = new Dashboard(folder, route, record);
		d.Url = "http://localhost:" + port + "/";
		try
		{
			d.listener.Prefixes.Add(d.Url);
			d.listener.Start();
		}
		catch(Exception e)
		{
			Console.WriteLine("dashboard: couldn't open {0} ({1}); training goes on without it. Another port: --dashboard-port N", d.Url, e.Message);
			return null;
		}
		new Thread(d.Serve) { IsBackground = true }.Start();
		Console.SetOut(new EventWriter(Console.Out, d));
		return d;
	}

	// A new copy of the map's leaderboard, for the page's place on it.
	public void SetBoard(Leaderboard b)
	{
		string json = Json(new Dictionary<string, object>
		{
			["trackId"] = b.trackId,
			["track"] = b.trackName,
			["map"] = trackName,
			["url"] = b.Url,
			["fetched"] = new DateTimeOffset(DateTime.SpecifyKind(b.fetched, DateTimeKind.Utc)).ToUnixTimeMilliseconds(),
			["times"] = b.times,
			["players"] = b.players,
		});
		lock(gate)
		{
			board = json;
			boardVersion++;
		}
	}

	// A printed line, for the page's log.
	public void Event(string text)
	{
		if(text.Trim().Length == 0) return;
		lock(gate)
		{
			eventCount++;
			events.Add(Json(new Dictionary<string, object> { ["n"] = eventCount, ["t"] = Now(), ["text"] = text.TrimEnd() }));
			if(events.Count > MaxEvents) events.RemoveRange(0, events.Count - MaxEvents);
		}
	}

	// One car of the generation running now.
	public void Car(int gen, int index, int count, int port, GameTrainer.Result r, bool bigJump)
	{
		string json = Json(new Dictionary<string, object>
		{
			["car"] = index + 1,
			["port"] = port,
			["finished"] = r.finished,
			["time"] = R(r.time),
			["progress"] = R(r.finished ? 100f : 100f * r.distance / Math.Max(1f, r.routeLength)),
			["why"] = r.why,
			["kind"] = index == 0 && gen > 1 ? "carried" : bigJump ? "big" : "normal",
			["text"] = GameTrainer.Describe(r),
		});
		lock(gate)
		{
			if(gen != liveGen) { cars.Clear(); liveGen = gen; }
			liveCars = count;
			cars[index] = json;
		}
	}

	public class Explorer { public int index; public float strayed, at; public bool outsideBand; }

	// Everything about a generation that just ended.
	public void Generation(int trackGen, int gen, GameTrainer.Result[] results, int[] order, int firstBig,
		List<Explorer> explorers, bool? repeated, bool newBest, bool newLine, float bestSoFar,
		Route route, Route gradeLine, TopLines topLines, Band band, SpeedProfile speeds,
		NN mythBest, List<NN> kept, int believed, int doubted, GameTrainer.Result[] mythTests)
	{
		GameTrainer.Result top = results[order[0]];
		float[] finishes = results.Where(r => r.finished).Select(r => r.time).OrderBy(t => t).ToArray();
		GameTrainer.Result[] jumps = results.Skip(firstBig).ToArray();
		Dictionary<string, object> g = new Dictionary<string, object>
		{
			["gen"] = trackGen,
			["run"] = gen,
			["at"] = Now(),
			["best"] = top.finished ? (object)R(top.time) : null,
			["bestText"] = GameTrainer.Describe(top),
			["progress"] = R(top.finished ? 100f : 100f * top.distance / Math.Max(1f, top.routeLength)),
			["bestSoFar"] = bestSoFar < float.MaxValue ? (object)R(bestSoFar) : null,
			["cars"] = results.Length,
			["finishes"] = finishes.Select(R).ToArray(),
			["bigFinished"] = jumps.Count(r => r.finished),
			["big"] = jumps.Length,
			["explorers"] = explorers.Select(e => new Dictionary<string, object>
				{ ["car"] = e.index + 1, ["text"] = GameTrainer.Describe(results[e.index]), ["strayed"] = R(e.strayed), ["at"] = R(e.at), ["band"] = e.outsideBand }).ToArray(),
			["repeated"] = repeated,
			["newBest"] = newBest,
			["newLine"] = newLine,
			["bandLines"] = band != null ? band.lineCount : 0,
			["bandWidest"] = band != null ? (object)R(Enumerable.Range(0, band.lo.Length).Max(b => band.hi[b] - band.lo[b])) : null,
			["myth"] = mythBest == null ? null : MythStats(results, mythBest, kept, believed, doubted, mythTests),
			["tech"] = Techniques.RewardShare > 0 ? TechStats(results, order) : null,
			["punish"] = Punish.Share > 0 ? PunishStats(results, order) : null,
			["walls"] = Punish.WallSeconds > 0 ? WallStats(results, order) : null,
		};
		string line = Json(g);
		string geometry = Geometry(route, gradeLine, topLines, band, speeds, top, explorers.Select(e => results[e.index]).ToList(), mythBest);
		lock(gate)
		{
			gens.Add(line);
			geo = geometry;
			geoVersion++;
		}
		try { File.AppendAllText(statsPath, line + "\n"); }
		catch(IOException) { }
	}

	// A generation's technique rewards: how many finishers gained time with a technique,
	// how many with each, the most one gained and with what, and how many of the kept
	// brains had one (see Techniques).
	static Dictionary<string, object> TechStats(GameTrainer.Result[] results, int[] order)
	{
		GameTrainer.Result[] gained = results.Where(r => r.techGain > 0).ToArray();
		GameTrainer.Result most = gained.OrderByDescending(r => r.techGain).FirstOrDefault();
		int keep = Math.Min(GameTrainer.eliteCount, order.Length);
		return new Dictionary<string, object>
		{
			["finishers"] = results.Count(r => r.finished),
			["cars"] = gained.Length,
			["by"] = gained.SelectMany(r => r.techUsed.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
				.GroupBy(n => n).ToDictionary(g => g.Key, g => (object)g.Count()),
			["most"] = most != null ? (object)R(most.techGain) : null,
			["mostUsed"] = most != null ? most.techUsed : null,
			["kept"] = order.Take(keep).Count(i => results[i].techGain > 0),
			["keptOf"] = keep,
		};
	}

	// A generation's wall hits: whether the plugin reports them at all, how many cars hit
	// a wall, how many times a car did on average (over the cars that hit one, and over
	// all of them), how many of the kept brains did, and how often and where the
	// generation's best run did (see Punish.Walls).
	static Dictionary<string, object> WallStats(GameTrainer.Result[] results, int[] order)
	{
		GameTrainer.Result[] hit = results.Where(r => r.walls.hits > 0).ToArray();
		GameTrainer.Result best = results[order[0]];
		int keep = Math.Min(GameTrainer.eliteCount, order.Length);
		return new Dictionary<string, object>
		{
			["said"] = results.Any(r => r.saysWall),
			["cars"] = hit.Length,
			["of"] = results.Length,
			["mean"] = hit.Length > 0 ? (object)R((float)hit.Average(r => (double)r.walls.hits)) : null,
			["meanAll"] = R((float)results.Average(r => (double)r.walls.hits)),
			["kept"] = order.Take(keep).Count(i => results[i].walls.hits > 0),
			["keptOf"] = keep,
			["best"] = best.walls.hits,
			["bestAt"] = best.walls.at.Take(8).Select(a => (object)R(a)).ToArray(),
		};
	}

	// A generation's punishments: how many finishers lost speed for nothing, how much each
	// lost on average, how many of the kept brains did, and what the generation's best
	// run lost and where it lost the most (see Punish).
	static Dictionary<string, object> PunishStats(GameTrainer.Result[] results, int[] order)
	{
		GameTrainer.Result[] punished = results.Where(r => r.punished > 0).ToArray();
		GameTrainer.Result best = results[order[0]];
		int keep = Math.Min(GameTrainer.eliteCount, order.Length);
		return new Dictionary<string, object>
		{
			["cars"] = punished.Length,
			["of"] = results.Count(r => r.finished),
			["mean"] = punished.Length > 0 ? (object)R(punished.Average(r => r.wasted)) : null,
			["kept"] = order.Take(keep).Count(i => results[i].punished > 0),
			["keptOf"] = keep,
			["best"] = R(best.wasted),
			["bestPlaces"] = best.wastedPlaces,
			["bestFrom"] = best.wasted > 0 ? (object)R(best.wastedWorst.from) : null,
			["bestTo"] = best.wasted > 0 ? (object)R(best.wastedWorst.to) : null,
			["bestMost"] = best.wasted > 0 ? (object)R(best.wastedWorst.seconds) : null,
		};
	}

	// A generation and the myth: how often cars saw it and stood in its shadow, how
	// much the kept brains trust it, how much the best brain's weights listen to it,
	// and the myth test's runs if there was one.
	static Dictionary<string, object> MythStats(GameTrainer.Result[] results, NN best, List<NN> kept, int believed, int doubted,
		GameTrainer.Result[] tests)
	{
		Myth.Run[] runs = results.Where(r => r.myth != null).Select(r => r.myth).ToArray();
		float[] trusts = kept.Select(Myth.MeanTrust).ToArray();
		Func<GameTrainer.Result, object> test = r => r == null ? null : new Dictionary<string, object>
			{ ["finished"] = r.finished, ["time"] = R(r.time), ["text"] = GameTrainer.Describe(r) };
		return new Dictionary<string, object>
		{
			["visions"] = R(runs.Length > 0 ? (float)runs.Average(m => m.visions) : 0),
			["sparks"] = R(runs.Length > 0 ? (float)runs.Average(m => m.sparks) : 0),
			["shadow"] = R(100f * runs.Sum(m => m.TotalShadow) / Math.Max(1, runs.Sum(m => m.TotalSteps))),
			["seeing"] = R(100f * runs.Sum(m => m.TotalVision) / Math.Max(1, runs.Sum(m => m.TotalSteps))),
			["trust"] = R(trusts.Length > 0 ? trusts.Average() : 1),
			["trustMin"] = R(trusts.Length > 0 ? trusts.Min() : 1),
			["trustMax"] = R(trusts.Length > 0 ? trusts.Max() : 1),
			["keptTrust"] = trusts.Select(R).ToArray(),
			["bestTrust"] = R(Myth.MeanTrust(best)),
			["faith"] = R(Myth.Faith(best)),
			["believed"] = believed,
			["doubted"] = doubted,
			["usual"] = tests != null ? test(results[0]) : null,
			["without"] = tests != null ? test(tests[0]) : null,
			["always"] = tests != null ? test(tests[1]) : null,
		};
	}

	// The track and the runs on it, for the map and the along-the-route charts.
	string Geometry(Route route, Route gradeLine, TopLines topLines, Band band, SpeedProfile speeds,
		GameTrainer.Result top, List<GameTrainer.Result> explorers, NN mythBest)
	{
		Dictionary<string, object> g = new Dictionary<string, object>();
		if(mythBest != null && mythBest.trust != null)
		{
			g["mythTrust"] = mythBest.trust.Select(R).ToArray();
			g["mythSection"] = Myth.Section;
		}
		g["route"] = Points(route.xs, route.ys, 1);
		g["bestLine"] = gradeLine != route ? Points(gradeLine.xs, gradeLine.ys, 1) : null;
		g["topLines"] = topLines.lines.Select(l => new Dictionary<string, object> { ["time"] = R(l.time), ["points"] = Points(l.path.xs, l.path.ys, 1) }).ToArray();
		g["genBest"] = new Dictionary<string, object> { ["text"] = GameTrainer.Describe(top), ["points"] = Points(top.pathX, top.pathZ, 5) };
		g["wrLine"] = wrLine;
		g["blocks"] = blockShapes;
		g["explorers"] = explorers.Select(r => new Dictionary<string, object> { ["text"] = GameTrainer.Describe(r), ["points"] = Points(r.pathX, r.pathZ, 5) }).ToArray();

		float[] marks = Marks(route);
		g["marks"] = marks.Select(R).ToArray();
		if(band != null)
		{
			List<float[]> left = new List<float[]>(), right = new List<float[]>();
			List<object> width = new List<object>();
			foreach(float s in marks)
			{
				float qx, qy, ax, ay, bx, by;
				route.PointAt(s, out qx, out qy);
				route.PointAt(s - 1f, out ax, out ay);
				route.PointAt(s + 1f, out bx, out by);
				float tx = bx - ax, ty = by - ay, len = Math.Max(1e-6f, (float)Math.Sqrt(tx * tx + ty * ty));
				float nx = -ty / len, ny = tx / len;   // positive Across (see Band.Across)
				int b = Band.BinOf(s, band.binSize, band.lo.Length);
				left.Add(new[] { R(qx + nx * band.lo[b]), R(qy + ny * band.lo[b]) });
				right.Add(new[] { R(qx + nx * band.hi[b]), R(qy + ny * band.hi[b]) });
				width.Add(R(band.hi[b] - band.lo[b]));
			}
			g["bandLo"] = left;
			g["bandHi"] = right;
			g["bandWidth"] = width;
		}

		float[] times = WorldRecord.TimesAt(route, top.memory.Times, top.memory.along, marks);
		g["genSpeed"] = SpeedsAt(top.memory.along, top.memory.speeds, marks);
		if(wrTimes != null)
		{
			g["wrSpeed"] = wrSpeeds;
			g["wrGap"] = times.Select((t, i) => N(t - wrTimes[i])).ToArray();
		}
		if(speeds != null)
			g["refSpeed"] = marks.Select(s => (object)R(speeds.At(s) * 3.6f)).ToArray();
		return Json(g);
	}

	// The drivable blocks: their name, kind, the cells they cover (x0, z0, x1, z1, in
	// meters) and their levels (y0, y1, in meters), and whether one is the start, a
	// checkpoint or the finish.
	static object BlockShapes(TrackBlocks blocks)
	{
		float c = TrackBlocks.CellSize, h = TrackBlocks.LevelHeight;
		return blocks.blocks.Where(b => TrackBlocks.Drivable(b.name) || TrackBlocks.Role(b.name) != null).Select(b =>
		{
			int x0, z0, x1, z1, y0, y1;
			TrackBlocks.Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			return new Dictionary<string, object>
			{
				["n"] = b.name,
				["k"] = TrackBlocks.KindOf(b.name).ToString().ToLowerInvariant(),
				["c"] = new[] { x0 * c, z0 * c, x1 * c, z1 * c },
				["y"] = new[] { y0 * h, y1 * h },
				["role"] = TrackBlocks.Role(b.name),
			};
		}).ToArray();
	}

	static float[] Marks(Route route)
	{
		int n = (int)(route.length / Mark) + 1;
		return Enumerable.Range(0, n).Select(i => i * Mark).ToArray();
	}

	// A run's speed (m/s) when it first reached each mark, in km/h; null past where it got to.
	// The same measure as best_speeds.txt (see SpeedProfile.FromRun).
	static object[] SpeedsAt(IList<float> along, IList<float> speeds, float[] marks)
	{
		object[] v = new object[marks.Length];
		int m = 0;
		for(int i = 0; i < along.Count && m < marks.Length; i++)
			while(m < marks.Length && along[i] >= marks[m]) v[m++] = N(speeds[i] * 3.6f);
		return v;
	}

	static List<float[]> Points(IList<float> xs, IList<float> ys, int step)
	{
		List<float[]> p = new List<float[]>();
		for(int i = 0; i < xs.Count; i += step) p.Add(new[] { R(xs[i]), R(ys[i]) });
		if(xs.Count > 0 && (xs.Count - 1) % step != 0) p.Add(new[] { R(xs[xs.Count - 1]), R(ys[ys.Count - 1]) });
		return p;
	}

	void Serve()
	{
		while(listener.IsListening)
		{
			HttpListenerContext c;
			try { c = listener.GetContext(); }
			catch(Exception) { return; }
			try { Answer(c); }
			catch(Exception) { }
			finally { try { c.Response.Close(); } catch(Exception) { } }
		}
	}

	void Answer(HttpListenerContext c)
	{
		string path = c.Request.Url.AbsolutePath;
		string body, type = "application/json";
		if(path == "/" || path == "/" + PageFile)
		{
			string page = FindPage();
			body = page != null ? File.ReadAllText(page) : "<p>" + PageFile + " is missing: it belongs next to the program.</p>";
			type = "text/html; charset=utf-8";
		}
		else if(path == "/api/state")
		{
			int since, eventsSince;
			int.TryParse(c.Request.QueryString["since"], out since);
			int.TryParse(c.Request.QueryString["events"], out eventsSince);
			lock(gate)
			{
				since = Math.Max(0, Math.Min(since, gens.Count));
				StringBuilder sb = new StringBuilder();
				sb.Append("{\"info\":").Append(info);
				sb.Append(",\"total\":").Append(gens.Count);
				sb.Append(",\"from\":").Append(since);
				sb.Append(",\"gens\":[").Append(string.Join(",", gens.Skip(since))).Append(']');
				sb.Append(",\"live\":{\"gen\":").Append(liveGen).Append(",\"count\":").Append(liveCars);
				sb.Append(",\"cars\":[").Append(string.Join(",", cars.OrderBy(k => k.Key).Select(k => k.Value))).Append("]}");
				// the lines printed since the page's last one (all kept ones if it is from an earlier run)
				int fresh = eventsSince > eventCount ? events.Count : Math.Min(events.Count, eventCount - eventsSince);
				sb.Append(",\"events\":[").Append(string.Join(",", events.Skip(events.Count - fresh))).Append(']');
				sb.Append(",\"geoVersion\":").Append(geoVersion);
				sb.Append(",\"boardVersion\":").Append(boardVersion).Append('}');
				body = sb.ToString();
			}
		}
		else if(path == "/api/geo")
		{
			lock(gate) body = "{\"version\":" + geoVersion + ",\"geo\":" + geo + "}";
		}
		else if(path == "/api/board")
		{
			lock(gate) body = "{\"version\":" + boardVersion + ",\"board\":" + board + "}";
		}
		else
		{
			c.Response.StatusCode = 404;
			body = "not found";
			type = "text/plain";
		}
		byte[] bytes = Encoding.UTF8.GetBytes(body);
		c.Response.ContentType = type;
		c.Response.Headers["Cache-Control"] = "no-store";
		c.Response.ContentLength64 = bytes.Length;
		c.Response.OutputStream.Write(bytes, 0, bytes.Length);
	}

	// The page, next to where training was started or next to the program.
	static string FindPage()
	{
		foreach(string dir in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
		{
			string p = Path.Combine(dir, PageFile);
			if(File.Exists(p)) return p;
		}
		return null;
	}

	static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); }
	static float R(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? 0 : (float)Math.Round(v, 3); }
	static object N(float v) { return float.IsNaN(v) || float.IsInfinity(v) ? null : (object)(float)Math.Round(v, 3); }
	static string Json(object o) { return JsonSerializer.Serialize(o); }

	// Passes everything printed to the console on, and gives each line to the page.
	class EventWriter : TextWriter
	{
		readonly TextWriter inner;
		readonly Dashboard dash;
		readonly StringBuilder line = new StringBuilder();

		public EventWriter(TextWriter inner, Dashboard dash)
		{
			this.inner = inner;
			this.dash = dash;
		}

		public override Encoding Encoding { get { return inner.Encoding; } }

		public override void Write(char ch)
		{
			inner.Write(ch);
			if(ch == '\n') { dash.Event(line.ToString()); line.Clear(); }
			else if(ch != '\r') line.Append(ch);
		}

		public override void Write(string s)
		{
			if(s == null) return;
			inner.Write(s);
			foreach(char ch in s)
			{
				if(ch == '\n') { dash.Event(line.ToString()); line.Clear(); }
				else if(ch != '\r') line.Append(ch);
			}
		}

		public override void Flush() { inner.Flush(); }
	}
}
