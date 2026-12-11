using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;

// The map's leaderboard on TMNF-Exchange (tmnf.exchange): each player's best replay
// there, fastest first, kept in tracks/<map>/leaderboard.txt. Training fetches it again
// in the background when the copy is older than MaxAge, and says what place the
// track's best time would take on it (on the dashboard, and in the console with each
// new best). --no-leaderboard turns it off.
//
// Each track has its own, in its own folder, so A01-Race's times are never compared
// with A02-Race's. The map is found on the site by the map's id (its uid) in the
// track's world-record replay (wr.Replay.Gbx), which names exactly one map; failing
// that, by its exact name, if only one track on the site has it. The uid is saved
// with the leaderboard, and a copy whose uid isn't the replay's (a record of another
// map imported since) is looked up again. To use another of the site's tracks, put
// its number (from the address of its page) in the file's first line,
// "track <number>", and delete the "uid" line; the next fetch uses it.
public class Leaderboard
{
	public const string FileName = "leaderboard.txt";
	public const string Site = "https://tmnf.exchange";
	public static readonly TimeSpan MaxAge = TimeSpan.FromHours(12);
	const int PageSize = 1000, MaxPages = 100;

	public int trackId;
	public string trackName = "";
	public string uid = "";                               // the map's id, when it was found by it
	public DateTime fetched;                              // UTC
	public List<int> times = new List<int>();             // ms, fastest first, one per player
	public List<string> players = new List<string>();

	public string Url { get { return Site + "/trackshow/" + trackId; } }
	public int Count { get { return times.Count; } }
	public bool Stale { get { return DateTime.UtcNow - fetched > MaxAge; } }

	// The place a time would take: one more than the players strictly faster, so a tie
	// shares the place.
	public int Place(float seconds)
	{
		int ms = (int)Math.Round(seconds * 1000);
		int lo = 0, hi = times.Count;
		while(lo < hi)
		{
			int mid = (lo + hi) / 2;
			if(times[mid] < ms) lo = mid + 1; else hi = mid;
		}
		return lo + 1;
	}

	public static string Ordinal(int n)
	{
		int t = n % 100;
		string s = t >= 11 && t <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
		return n.ToString("N0", CultureInfo.InvariantCulture) + s;
	}

	// One line for the console: where this time would place.
	public string Describe(float seconds)
	{
		int place = Place(seconds);
		string next = place > 1
			? string.Format(CultureInfo.InvariantCulture, "; {0} is {1:0.000}s by {2}", Ordinal(place - 1), times[place - 2] / 1000f, players[place - 2])
			: "";
		return string.Format(CultureInfo.InvariantCulture, "leaderboard: {0:0.000}s would be {1} of {2:N0} on TMNF-Exchange ({3}){4}",
			seconds, Ordinal(place), Count + (place > Count ? 1 : 0), Url, next);
	}

	// File format: "track <id> <name>", "fetched <UTC time>", then "<ms> <player>" per line, fastest first.
	public static Leaderboard Load(string folder)
	{
		string path = Path.Combine(folder, FileName);
		if(!File.Exists(path)) return null;
		Leaderboard b = new Leaderboard();
		foreach(string line in File.ReadAllLines(path, Encoding.UTF8))
		{
			string[] p = line.Split(new[] { ' ' }, 2);
			if(p.Length < 2) continue;
			if(p[0] == "track")
			{
				string[] q = p[1].Split(new[] { ' ' }, 2);
				int.TryParse(q[0], out b.trackId);
				if(q.Length > 1) b.trackName = q[1];
			}
			else if(p[0] == "uid")
				b.uid = p[1].Trim();
			else if(p[0] == "fetched")
				DateTime.TryParse(p[1], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out b.fetched);
			else if(int.TryParse(p[0], out int ms))
			{
				b.times.Add(ms);
				b.players.Add(p[1]);
			}
		}
		return b;
	}

	public void Save(string folder)
	{
		List<string> text = new List<string>
		{
			"track " + trackId + " " + trackName,
			"uid " + uid,
			"fetched " + fetched.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
		};
		for(int i = 0; i < times.Count; i++) text.Add(times[i] + " " + players[i]);
		File.WriteAllLines(Path.Combine(folder, FileName), text, new UTF8Encoding(false));
	}

	static readonly HttpClient http = MakeClient();

	static HttpClient MakeClient()
	{
		HttpClient h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
		h.DefaultRequestHeaders.UserAgent.ParseAdd("TrackmaniaNN/1.0");
		return h;
	}

	static JsonElement[] Get(string pathAndQuery)
	{
		string json = http.GetStringAsync(Site + pathAndQuery).GetAwaiter().GetResult();
		using(JsonDocument d = JsonDocument.Parse(json))
			return d.RootElement.GetProperty("Results").EnumerateArray().Select(e => e.Clone()).ToArray();
	}

	// Finds the track on the site (keeping the one the old copy used, if any) and reads
	// its whole leaderboard. Throws if the site can't be reached or the map isn't found.
	public static Leaderboard Fetch(string folder, Leaderboard old)
	{
		string map = Tracks.Name(folder);
		string mapUid = MapUid(folder);
		// keep the old copy's track, unless it was found by a uid that isn't this map's
		bool keep = old != null && old.trackId > 0 && old.IsFor(mapUid);
		Leaderboard b = keep ? new Leaderboard { trackId = old.trackId, trackName = old.trackName, uid = old.uid } : new Leaderboard { trackName = map };
		if(b.trackId == 0)
		{
			JsonElement[] found = new JsonElement[0];
			if(mapUid.Length > 0)
			{
				found = Get("/api/tracks?fields=TrackId,TrackName&uid=" + Uri.EscapeDataString(mapUid));
				if(found.Length > 0) b.uid = mapUid;
			}
			if(found.Length == 0)
				found = Get("/api/tracks?fields=TrackId,TrackName&count=100&name=" + Uri.EscapeDataString(map))
					.Where(t => string.Equals(t.GetProperty("TrackName").GetString(), map, StringComparison.OrdinalIgnoreCase)).ToArray();
			if(found.Length == 0) throw new InvalidDataException("no track named " + map + " on TMNF-Exchange");
			if(found.Length > 1)
				throw new InvalidDataException(found.Length + " tracks named " + map + " on TMNF-Exchange; import the map's record (--game wr) so its id picks the right one, or put the right one's number in " + FileName + " as \"track <number>\"");
			b.trackId = found[0].GetProperty("TrackId").GetInt32();
			b.trackName = found[0].GetProperty("TrackName").GetString() ?? map;
			Console.WriteLine("leaderboard: {0} is {1} on TMNF-Exchange (found by its {2}): {3}",
				map, b.trackName, b.uid.Length > 0 ? "map id, from the record's replay" : "name", b.Url);
		}

		// Every replay, a page at a time; a player's best has a Position, their others don't.
		List<KeyValuePair<int, string>> best = new List<KeyValuePair<int, string>>();
		long after = 0;
		for(int page = 0; page < MaxPages; page++)
		{
			string q = "/api/replays?fields=ReplayId,ReplayTime,User.Name,Position&count=" + PageSize + "&trackId=" + b.trackId + (after > 0 ? "&after=" + after : "");
			string json = http.GetStringAsync(Site + q).GetAwaiter().GetResult();
			bool more;
			using(JsonDocument d = JsonDocument.Parse(json))
			{
				JsonElement results = d.RootElement.GetProperty("Results");
				foreach(JsonElement r in results.EnumerateArray())
				{
					after = r.GetProperty("ReplayId").GetInt64();
					if(r.GetProperty("Position").ValueKind == JsonValueKind.Null) continue;
					string name = r.TryGetProperty("User", out JsonElement u) && u.TryGetProperty("Name", out JsonElement n) ? n.GetString() ?? "" : "";
					best.Add(new KeyValuePair<int, string>(r.GetProperty("ReplayTime").GetInt32(), name.Replace('\n', ' ').Replace('\r', ' ')));
				}
				more = d.RootElement.TryGetProperty("More", out JsonElement m) && m.GetBoolean() && results.GetArrayLength() > 0;
			}
			if(!more) break;
		}
		foreach(KeyValuePair<int, string> p in best.OrderBy(p => p.Key))
		{
			b.times.Add(p.Key);
			b.players.Add(p.Value);
		}
		b.fetched = DateTime.UtcNow;
		return b;
	}

	// The map id in the track's world-record replay, or "" without one.
	static string MapUid(string folder)
	{
		string replay = Path.Combine(folder, WorldRecord.ReplayFile);
		try { return File.Exists(replay) ? GbxReplay.Read(replay).mapUid : ""; }
		catch(Exception) { return ""; }
	}

	// False for a copy found by another map's id (a record of another map imported since).
	bool IsFor(string mapUid) { return uid.Length == 0 || mapUid.Length == 0 || uid == mapUid; }

	// The copy training uses; changed by Keep's thread.
	static volatile Leaderboard current;
	public static Leaderboard Current { get { return current; } }

	// Starts with the saved copy, and fetches a new one in the background now if it is
	// missing or old, then again every MaxAge. onNew is called with each one.
	public static void Keep(string folder, Action<Leaderboard> onNew)
	{
		Leaderboard saved = Load(folder);
		if(saved != null && !saved.IsFor(MapUid(folder)))
		{
			Console.WriteLine("leaderboard: the saved one is for another map ({0}); looking this one up again", saved.trackName);
			saved.trackId = 0;
			saved.times.Clear();
			saved.players.Clear();
		}
		if(saved != null && saved.Count > 0)
		{
			current = saved;
			onNew(saved);
		}
		new Thread(() =>
		{
			while(true)
			{
				Leaderboard have = current ?? saved;
				TimeSpan wait = have == null || have.Count == 0 ? TimeSpan.Zero : MaxAge - (DateTime.UtcNow - have.fetched);
				if(wait > TimeSpan.Zero) Thread.Sleep(wait);
				try
				{
					Leaderboard b = Fetch(folder, have);
					b.Save(folder);
					current = b;
					Console.WriteLine("leaderboard: {0:N0} players on TMNF-Exchange for {1} ({2})", b.Count, b.trackName, b.Url);
					onNew(b);
				}
				catch(Exception e)
				{
					Console.WriteLine("leaderboard: couldn't read it from TMNF-Exchange ({0}); trying again in an hour{1}",
						e.Message, have != null && have.Count > 0 ? ", keeping the copy from " + have.fetched.ToLocalTime().ToString("g", CultureInfo.InvariantCulture) : "");
					Thread.Sleep(TimeSpan.FromHours(1));
				}
			}
		}) { IsBackground = true }.Start();
	}
}
