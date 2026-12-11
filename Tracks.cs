using System;
using System.IO;
using System.Linq;

// Everything that belongs to one map is kept in its folder, tracks/<name>/:
//   route.txt         the racing line you drove (--game record <name>); the brains steer by it
//   best_line.txt     with --follow-best, the fastest finish so far, used for grading
//   best_speeds.txt   the best run's speed every 2 m along route.txt (input 14)
//   top_lines.txt     the fastest different lines, which make the band (see Band.cs)
//   stats.jsonl       one line per generation, for the dashboard (see Dashboard.cs)
//   leaderboard.txt   the map's leaderboard on TMNF-Exchange (see Leaderboard.cs)
//   game_best.brain   the best brain of the latest generation trained on this map, with
//                     the band and speeds it drove with (game_best.band.txt, .speeds.txt)
//   generations.txt   the map's generation count and best time (see TrackHistory)
//   brains/           the map's saved best brains (see TrackHistory)
//   replays/          the game's replay of each run that beat the map's best time (see
//                     GameTrainer.AskForReplay)
//   wr.Replay.Gbx, wr.txt, wr_line.txt   its world record, if imported (see WorldRecord)
//   blocks.txt        the map's blocks, read from the map or a replay of it (see Blocks.cs)
//   map_line.txt      the line made from the map's blocks alone (see MapLine.cs); it is
//                     route.txt too when no one has driven or imported a line
//   train.log         what training printed, if you kept it with Tee-Object
// A track is named on the command line by its folder: --game train A02-Race.
public static class Tracks
{
	public const string Folder = "tracks";
	public const string RouteFile = "route.txt", BestLineFile = "best_line.txt", SpeedsFile = "best_speeds.txt",
		BrainFile = "game_best.brain";

	public static string PathOf(string track) { return Path.Combine(Folder, track); }
	public static string Route(string folder) { return Path.Combine(folder, RouteFile); }
	public static string BestLine(string folder) { return Path.Combine(folder, BestLineFile); }
	public static string Speeds(string folder) { return Path.Combine(folder, SpeedsFile); }
	public static string Brain(string folder) { return Path.Combine(folder, BrainFile); }
	public static string Name(string folder) { return Path.GetFileName(folder.TrimEnd('\\', '/')); }

	// The folder for a track named on the command line: a name in tracks/ (A02-Race) or
	// a folder's path (tracks\A02-Race). With no name, the track trained most recently.
	// Null if there is no such track.
	public static string Find(string arg)
	{
		if(arg == null) return MostRecent();
		string trimmed = arg.TrimEnd('\\', '/');
		if(Directory.Exists(PathOf(trimmed))) return PathOf(trimmed);
		if(Directory.Exists(trimmed) && File.Exists(Route(trimmed))) return trimmed;
		return null;
	}

	// All track folders that have a recorded route.
	public static string[] All()
	{
		if(!Directory.Exists(Folder)) return new string[0];
		return Directory.GetDirectories(Folder).Where(d => File.Exists(Route(d))).OrderBy(d => d).ToArray();
	}

	// The track trained, or recorded, most recently: the newest generations.txt (written
	// every generation) or route.txt.
	public static string MostRecent()
	{
		return All().OrderByDescending(LastWrite).FirstOrDefault();
	}

	static DateTime LastWrite(string folder)
	{
		return new[] { Route(folder), Path.Combine(folder, TrackHistory.CountFile) }
			.Where(File.Exists).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
	}

	// The brain a track starts from when none is named: its own game_best.brain, or
	// else the most recent one from another track (so a new map starts from what the car
	// learned last), or else the sim's best.brain. Null if there is none.
	public static string StartingBrain(string folder)
	{
		if(File.Exists(Brain(folder))) return Brain(folder);
		string other = All().Select(Brain).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
		if(other != null) return other;
		return File.Exists(Program.BrainFile) ? Program.BrainFile : null;
	}

	// A line listing the tracks, for when the one asked for isn't there.
	public static string List()
	{
		string[] all = All();
		return all.Length == 0 ? "no tracks yet: record one with --game record <map name>"
			: "tracks: " + string.Join(", ", all.Select(Name));
	}
}
