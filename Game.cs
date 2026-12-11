using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// One step of the car, from the TrackmaniaNN link plugin (TrackmaniaNN.as) running
// inside TMInterface in TrackMania Nations Forever.
public class GameStep
{
	public int raceTime;              // ms since the start
	public int checkpoints;           // passed this run
	public int checkpointTotal;       // 0 until the first checkpoint
	public bool finished;
	public int finishTime;            // ms
	// bitmask: sliding 1 front left, 2 front right, 4 rear left, 8 rear right; on the
	// ground 16, 32, 64, 128 in the same order; 256 if the plugin sends the ground bits
	public int sliding;
	public float x, y, z;             // meters, y is up
	public float vx, vy, vz;          // m/s
	public float[] rot = new float[9];

	public float Time { get { return raceTime / 1000f; } }
	public float Speed { get { return (float)Math.Sqrt(vx * vx + vy * vy + vz * vz); } }

	// Sliding wheels per axle: 0, 0.5 (one wheel) or 1 (both).
	public float FrontSlip { get { return ((sliding & 1) != 0 ? 0.5f : 0f) + ((sliding & 2) != 0 ? 0.5f : 0f); } }
	public float RearSlip { get { return ((sliding & 4) != 0 ? 0.5f : 0f) + ((sliding & 8) != 0 ? 0.5f : 0f); } }

	// Whether the car's body has touched a wall since the step before (the game's lateral
	// contact), and whether the plugin says so at all: 1.3 and newer do.
	public bool Wall { get { return (sliding & 512) != 0; } }
	public bool SaysWall { get { return (sliding & 1024) != 0; } }

	// The share of wheels touching the ground: 0 in the air, 1 all four. An older plugin
	// that doesn't send the ground bits counts as all four.
	public float Grounded
	{
		get
		{
			if((sliding & 256) == 0) return 1f;
			int n = 0;
			for(int bit = 16; bit <= 128; bit <<= 1) if((sliding & bit) != 0) n++;
			return n / 4f;
		}
	}

	// The 12 directions the car's forward could be: the rotation matrix's 3 rows and
	// 3 columns, each either way round, flattened onto the ground (x, z). Which one is
	// forward is measured once (GameTrainer.Calibrate), so this code doesn't depend on
	// how the game stores the matrix.
	public const int AxisCount = 12;
	public void Axis(int index, out float ax, out float az)
	{
		int k = index % 6;
		float sign = index < 6 ? 1f : -1f;
		if(k < 3) { ax = rot[3 * k]; az = rot[3 * k + 2]; }       // row k
		else { ax = rot[k - 3]; az = rot[6 + k - 3]; }           // column k-3
		ax *= sign;
		az *= sign;
		float len = (float)Math.Sqrt(ax * ax + az * az);
		if(len < 1e-5f) { ax = 0; az = 0; return; }
		ax /= len;
		az /= len;
	}
}

// The connection was lost in the middle of a run; the run starts over.
public class RunLost : Exception { }

// Talks to one game window's plugin. Every step must be answered exactly once:
// with inputs, a restart, or a pass.
public class GameLink
{
	// TMNN_PORT lets a test talk to a fake plugin without touching the real game.
	public static readonly int BasePort = Environment.GetEnvironmentVariable("TMNN_PORT") != null
		? int.Parse(Environment.GetEnvironmentVariable("TMNN_PORT")) : 8500;

	public readonly int port;
	public string mapCommand;     // sent while the game is in the menus, e.g. "map MyTrack.Challenge.Gbx"
	public float speed = 1f;      // game speed while the window is in a race
	public bool draw = true;      // false: the game skips drawing in a race (TMInterface's draw_game), which runs faster
	// The speed and drawing asked for are set only while the window is in a race. Out of
	// one (the game starting, its sign-in screen, the menus) the window runs at normal
	// speed with its picture on, so it can be seen and clicked: a window whose picture
	// was switched off while it was still starting stayed at the sign-in screen.
	private int settingsFor;      // 0: nothing set on this connection yet, 1: set for a race, 2: for outside one
	public const int Starting = 16;   // the game's state while it starts up and signs in

	private TcpClient client;
	private BinaryReader reader;
	private BinaryWriter writer;
	private bool waitingShown;
	private bool unanswered;
	private DateTime lastMapCommand = DateTime.MinValue;
	// A window that leaves the race (the menus, a finish screen) sends no car steps, and
	// training would wait for it without a word: after StuckSeconds it says so.
	public const double StuckSeconds = 10;
	private bool stuckShown;
	private bool everAnswered;   // this window has sent something since the program started
	const string Silent = "it sends nothing";
	const string StartingUp = "the game is still starting, or is at its sign-in screen";
	// A connection that was made and then dropped takes its run with it (lost), and a
	// window that doesn't come back within StuckSeconds has probably closed (goneSince).
	private bool lost;
	private DateTime? goneSince;
	private bool goneShown;

	public GameLink(int port)
	{
		this.port = port;
	}

	// The next step of the car. Waits through menus and countdowns.
	public GameStep Next()
	{
		if(unanswered) Pass();
		DateTime since = DateTime.Now;
		while(true)
		{
			try
			{
				if(client == null) Connect();
				// The connection dropped while an answer was being sent, and this is a new
				// one: the run it was in the middle of is broken.
				if(lost) { lost = false; throw new RunLost(); }
				// wait up to a second for a message, so a window with nothing to say is noticed
				if(!client.Client.Poll(1000000, SelectMode.SelectRead)) { Stuck(since, Silent); continue; }
				int type = reader.ReadInt32();
				everAnswered = true;
				if(type == 1)
				{
					unanswered = true;
					GameStep step = ReadStep();
					if(settingsFor != 1)
					{
						settingsFor = 1;
						Command("set speed " + speed.ToString(CultureInfo.InvariantCulture));
						Command("set draw_game " + (draw ? "true" : "false"));
					}
					if(stuckShown)
					{
						// Back from outside the race: whatever run was going is broken, so
						// the car runs again from the start (the step is kept for the restart).
						stuckShown = false;
						Console.WriteLine("port {0}: back in the race", port);
						throw new RunLost();
					}
					return step;
				}
				if(type == 2)
				{
					int state = reader.ReadInt32();
					if(settingsFor != 2)
					{
						settingsFor = 2;
						Command("set speed 1");
						Command("set draw_game true");
					}
					Stuck(since, state == Starting ? StartingUp : "it is out of the race, game state " + state);
					// the map can't load before the game has started up and signed in
					if(mapCommand != null && state != Starting && (DateTime.Now - lastMapCommand).TotalSeconds > 15)
					{
						lastMapCommand = DateTime.Now;
						Command(mapCommand);
						Console.WriteLine("port {0}: loading the map ({1})", port, mapCommand);
					}
					continue;
				}
				throw new IOException("unexpected message " + type);
			}
			catch(Exception e) when(e is IOException || e is SocketException || e is ObjectDisposedException)
			{
				Close();
				if(!waitingShown)
				{
					// A window that answered and then drops has usually just reloaded the
					// plugin (its file changed), and takes the program again in a moment.
					if(lost && everAnswered)
						Console.WriteLine("port {0}: the window dropped the connection (the plugin reloading, or the window closing); connecting again", port);
					else
						Console.WriteLine("port {0}: waiting for the game. Is TMInterface turned on in the ModLoader profile, and the TrackmaniaNN link plugin enabled? ({1})", port, e.Message);
					waitingShown = true;
				}
				Thread.Sleep(2000);
				// The run is lost once, when the connection drops. After that this waits for
				// the window without a word, except to say once that it hasn't come back.
				if(lost) { lost = false; throw new RunLost(); }
				if(goneSince != null && !goneShown && (DateTime.Now - goneSince.Value).TotalSeconds >= StuckSeconds)
				{
					goneShown = true;
					Console.WriteLine("port {0}: no game on this port for {1} seconds, so its window has probably closed. To open it again: dotnet run --no-build -- --game launch 1 --port {0} (then load the map in it). It is picked up again once it is back.",
						port, StuckSeconds);
				}
			}
		}
	}

	void Stuck(DateTime since, string what)
	{
		if(stuckShown || (DateTime.Now - since).TotalSeconds < StuckSeconds) return;
		stuckShown = true;
		// A window that sends nothing at all, not even its game state, is neither drawing
		// nor racing: the plugin takes the program from the game's drawing or from its race,
		// and a window minimized outside a race (the menus, loading) does neither.
		string fix = what == Silent
			? "Is that window minimized outside a race? Restore it. If it is showing, pressing Delete in it restarts the race."
			: what == StartingUp
			? (mapCommand != null ? "If it asks, pick your profile or continue offline in that window; its map loads once it reaches the menus." : "If it asks, pick your profile or continue offline in that window, then load the map.")
			: "Is that window still in the race? Pressing Delete in it restarts the race.";
		Console.WriteLine("port {0}: no car steps for {1} seconds ({2}). {3} The other windows wait for it.",
			port, StuckSeconds, what, fix);
	}

	public bool HasUnanswered { get { return unanswered; } }

	public void Pass()
	{
		Answer(w => w.Write(0));
	}

	// The steering as the game takes it: -65536 (full left) to 65536.
	public static int SteerOf(Controls c)
	{
		return (int)Math.Round(Math.Max(-1f, Math.Min(1f, c.Steer)) * 65536);
	}

	public void Drive(Controls c)
	{
		Drive(SteerOf(c), c.Gas, c.Brake);
	}

	public void Drive(int steer, bool gas, bool brake)
	{
		Answer(w =>
		{
			w.Write(1);
			w.Write(steer);
			w.Write(gas ? 1 : 0);
			w.Write(brake ? 1 : 0);
		});
	}

	public void Restart()
	{
		Answer(w => w.Write(2));
	}

	// A real restart of the race, as the Delete key does. The game's own replay of a run
	// begins there (see "replays" in GameTrainer); every other restart rewinds, which is
	// quicker.
	public void StartOver()
	{
		Answer(w => w.Write(3));
	}

	// A TMInterface console command, such as "set speed 4".
	public void Command(string command)
	{
		byte[] text = Encoding.ASCII.GetBytes(command);
		Send(w =>
		{
			w.Write(10);
			w.Write(text.Length);
			w.Write(text);
		});
	}

	private void Answer(Action<BinaryWriter> write)
	{
		if(!unanswered) return;
		unanswered = false;
		Send(write);
	}

	private void Send(Action<BinaryWriter> write)
	{
		if(writer == null) return;
		try
		{
			write(writer);
			writer.Flush();
		}
		catch(Exception e) when(e is IOException || e is SocketException || e is ObjectDisposedException)
		{
			Close();
		}
	}

	private GameStep ReadStep()
	{
		GameStep s = new GameStep();
		s.raceTime = reader.ReadInt32();
		s.checkpoints = reader.ReadInt32();
		s.checkpointTotal = reader.ReadInt32();
		s.finished = reader.ReadInt32() != 0;
		s.finishTime = reader.ReadInt32();
		s.sliding = reader.ReadInt32();
		s.x = reader.ReadSingle(); s.y = reader.ReadSingle(); s.z = reader.ReadSingle();
		s.vx = reader.ReadSingle(); s.vy = reader.ReadSingle(); s.vz = reader.ReadSingle();
		for(int i = 0; i < 9; i++) s.rot[i] = reader.ReadSingle();
		return s;
	}

	private void Connect()
	{
		client = new TcpClient();
		client.NoDelay = true;
		client.Connect("127.0.0.1", port);   // throws when no window is listening; Next's catch then closes the client
		NetworkStream stream = client.GetStream();
		reader = new BinaryReader(stream);
		writer = new BinaryWriter(stream);
		unanswered = false;
		waitingShown = false;
		goneSince = null;
		goneShown = false;
		Console.WriteLine("port {0}: connected", port);
		settingsFor = 0;
	}

	private void Close()
	{
		// reader is set once a connection is made, so one that was only tried isn't a loss
		if(reader != null)
		{
			lost = true;
			goneSince = DateTime.Now;
		}
		if(client != null) client.Close();
		client = null;
		reader = null;
		writer = null;
		unanswered = false;
	}
}

// Evolution in TrackMania Nations Forever, one or more game windows at once.
//
//   dotnet run -- --game launch [windows] [TMLoader profile]   opens the game windows
//   dotnet run -- --game record <track>                        you drive; saves tracks/<track>/route.txt, then calibrates
//   dotnet run -- --game calibrate                             measures which way is forward and right again
//   dotnet run -- --game train  [track] [brain file]           evolves, saves the track's game_best.brain
//   dotnet run -- --game drive  [track] [brain file]           replays one brain
//   dotnet run -- --game show   [track] [brain file]           the show window on its own (see Show)
//   dotnet run -- --game wr     <file.Replay.Gbx>              puts a world record in its track's folder
//   dotnet run -- --game route  <file.Replay.Gbx>              makes the track's route.txt from a replay, instead of record
//   dotnet run -- --game map    <file.Challenge.Gbx>           saves the map's blocks to its track's blocks.txt (see Blocks.cs)
//
// A track is a folder in tracks/ (see Tracks.cs), named by the map: A01-Race. With no
// track named, train, drive and show use the one trained most recently.
//
// Options for train and drive: --windows N (default 1), --speed X (game speed,
// default 1), --map <name> (loads that map in every window that is in the menus),
// --population N (cars per generation, default 20), --no-draw (the game skips drawing),
// --show (one more window, after the training ones, plays the fastest run back at
// normal speed), --follow-best (runs are graded along
// the fastest finish so far, once it beats the previous line's time by --follow-margin
// seconds, default 0.3; saved to the track's best_line.txt. The brains still steer by the route),
// --mutation plain|sized|judged (how children are mutated, default sized; judged is sized
// with the judge as well; see Sizing.cs and Judge.cs), --taught N (the gains net teaches
// N children a generation, default 0; see Gains.cs).
public static class GameTrainer
{
	public const string AxesFile = "axes.txt";             // shared by every map: the car is the same
	public const string PluginFile = "TrackmaniaNN.as";
	const float SpeedBin = 2f;                             // meters per entry in a track's best_speeds.txt

	public static int populationSize = 20;
	public static int eliteCount = 4;
	public static float mutationChance = 0.05f;   // per weight, as in the sim
	public static float mutationAmount = 0.2f;
	// Big jumps: this share of each generation is mutated harder (see Evolution.Breed).
	public static float bigJumpShare = 0.25f;
	public const float BigJumpChance = 0.1f;                   // per weight, twice the small step's
	public const float BigJumpMin = 0.3f, BigJumpMax = 1.0f;   // the most a weight moves, picked per child
	// Exploring: besides the elites, this many more brains are kept each generation:
	// the best cars that went at least exploreGap meters outside the band somewhere,
	// or before the track has a band, from the best car's path (see PickExplorers).
	public static int explorers = 1;
	public static float exploreGap = 3f;
	// The live dashboard (see Dashboard.cs). With it on, each car's line goes to the
	// page instead of the console, unless --car-lines.
	static int dashboardPort = Dashboard.DefaultPort;
	static bool useDashboard = true, carLines;
	static Dashboard dash;
	// The myth (see Myth.cs): on when the track has a world record, unless --no-myth.
	// Every mythTest generations, the best brain also drives with no visions and with
	// the myth shown the whole way, to see how much it leans on it (0: never).
	static bool useMyth = true;
	static bool wallsSaid;        // the console has said that the plugin doesn't report wall hits
	static int mythTest = 20;
	// The map's place on TMNF-Exchange's leaderboard (see Leaderboard.cs), unless --no-leaderboard.
	static bool useLeaderboard = true;

	// How children are mutated (--mutation plain|sized|judged; see Evolution.Mutation,
	// Sizing.cs and Judge.cs). The judge compares runs with the world record when the
	// track has one, or else with the best run.
	static Evolution.Mutation mutation = Evolution.Mutation.Sized;
	// The gains net (see Gains.cs): with --taught N it studies every run and teaches N
	// children of each generation. It is one file for every track, beside the tracks folder.
	static int taught;
	static Gains gains;

	public const float StallTime = 3f;        // seconds without progress
	public const float MaxOffRoute = 90f;     // meters from the line: fell off or lost (wide, so shortcuts can pay)
	public const float FinishBonus = 30f;     // fitness per second under the time limit
	public const float TieBreak = 0.1f;       // meters of credit per second sooner (see Scoring)

	static int forwardAxis;   // which GameStep.Axis is the car's forward
	static int side;          // +1 or -1: which perpendicular of forward is the car's right

	static readonly object consoleLock = new object();

	public static void Run(string[] argsIn)
	{
		List<string> args = argsIn.ToList();
		int windows = TakeInt(args, "--windows", 1);
		float speed = TakeFloat(args, "--speed", 1f);
		string map = TakeString(args, "--map");
		populationSize = TakeInt(args, "--population", populationSize);
		eliteCount = Math.Max(4, populationSize / 10);
		bool draw = !args.Remove("--no-draw");
		bool show = args.Remove("--show");
		int firstPort = TakeInt(args, "--port", GameLink.BasePort);   // for launch and show
		bool followBest = args.Remove("--follow-best");
		float followMargin = TakeFloat(args, "--follow-margin", 0.3f);
		bigJumpShare = Math.Max(0f, Math.Min(1f, TakeFloat(args, "--big-jumps", bigJumpShare)));
		explorers = Math.Max(0, TakeInt(args, "--explorers", explorers));
		exploreGap = Math.Max(0f, TakeFloat(args, "--explore-gap", exploreGap));
		dashboardPort = TakeInt(args, "--dashboard-port", dashboardPort);
		useDashboard = !args.Remove("--no-dashboard");
		carLines = args.Remove("--car-lines");
		useMyth = !args.Remove("--no-myth");
		mythTest = Math.Max(0, TakeInt(args, "--myth-test", mythTest));
		useLeaderboard = !args.Remove("--no-leaderboard");
		Techniques.RewardShare = Math.Max(0f, TakeFloat(args, "--tech-reward", Techniques.RewardShare));
		Punish.Share = Math.Max(0f, TakeFloat(args, "--punish", Punish.Share));
		Punish.WallSeconds = Math.Max(0f, TakeFloat(args, "--wall-hit", Punish.WallSeconds));
		string mutationName = TakeString(args, "--mutation");
		if(mutationName != null && !Enum.TryParse(mutationName, true, out mutation))
		{
			Console.WriteLine("--mutation takes plain, sized or judged");
			return;
		}
		taught = Math.Max(0, TakeInt(args, "--taught", 0));
		string mode = args.Count > 1 ? args[1] : "";

		if(mode == "wr")
		{
			if(args.Count < 3) { Console.WriteLine("usage: --game wr <file.Replay.Gbx>"); return; }
			WorldRecord.Import(args[2]);
			return;
		}
		if(mode == "route")
		{
			if(args.Count < 3) { Console.WriteLine("usage: --game route <file.Replay.Gbx>"); return; }
			WorldRecord.ImportRoute(args[2]);
			return;
		}
		if(mode == "map")
		{
			if(args.Count < 3) { Console.WriteLine("usage: --game map <file.Challenge.Gbx or file.Replay.Gbx>"); return; }
			TrackBlocks.Import(args[2], null);
			return;
		}
		if(mode == "launch")
		{
			Launch(args.Count > 2 ? int.Parse(args[2]) : 1, args.Count > 3 ? args[3] : "default", firstPort);
			return;
		}
		if(mode != "record" && mode != "calibrate" && mode != "train" && mode != "drive" && mode != "show")
		{
			Console.WriteLine("usage: --game launch|record|calibrate|train|drive|show [track] [brain file] [--windows N] [--speed X] [--map name]");
			Console.WriteLine("       --game wr <file.Replay.Gbx>");
			Console.WriteLine("       --game route <file.Replay.Gbx>");
			Console.WriteLine("       --game map <file.Challenge.Gbx>");
			return;
		}
		InstallPlugin();

		string trackArg = args.Count > 2 ? args[2] : null;
		GameLink[] links = Enumerable.Range(0, mode == "train" ? windows : 1)
			.Select(i => new GameLink(GameLink.BasePort + i) { speed = mode == "record" ? 1f : speed, draw = draw || mode == "record", mapCommand = MapCommand(map) })
			.ToArray();

		if(mode == "record")
		{
			if(trackArg == null)
			{
				Console.WriteLine("name the track: --game record <map name>, such as --game record A03-Race. Use the map's name, so a world record imported with --game wr goes in the same folder.");
				return;
			}
			string recordFolder = Tracks.Find(trackArg) ?? Tracks.PathOf(trackArg.TrimEnd('\\', '/'));
			Record(links[0], Tracks.Route(recordFolder));
			// The sim needs the axes too (to draw the track the right way round),
			// so measure them now, before any sim training on this route.
			if(!File.Exists(AxesFile)) Console.WriteLine("hands off the keyboard: the car now drives itself for two seconds");
			LoadOrCalibrate(links[0]);
			return;
		}
		if(mode == "calibrate")
		{
			if(File.Exists(AxesFile)) File.Delete(AxesFile);
			LoadOrCalibrate(links[0]);
			return;
		}
		string folder = Tracks.Find(trackArg);
		if(folder == null || !File.Exists(Tracks.Route(folder)))
		{
			Console.WriteLine(trackArg == null ? "no track yet: make its line first, with --game record <map name> and one clean run, or from a replay with --game route or --game map"
				: "no track named " + trackArg + " (it needs tracks\\" + trackArg + "\\route.txt). " + Tracks.List());
			if(trackArg != null && trackArg.EndsWith(".txt"))
				Console.WriteLine("tracks are named by their folder in tracks\\ now, such as --game train A01-Race");
			return;
		}

		Route route = Route.Load(Tracks.Route(folder));
		Console.WriteLine("track {0}: {1:0} m, {2} points, {3} checkpoints ({4})", Tracks.Name(folder), route.length, route.Count,
			route.checkpoints.Count, Path.GetFullPath(folder));
		rayBlocks = TrackBlocks.ForTrack(folder);
		if(rayBlocks != null) rayBlocks.Prepare();
		else Console.WriteLine("no blocks.txt for this track, so the rays read 0 (--game map with its map file reads them)");

		string mapCommand = MapCommand(map);
		if(mode == "show")
		{
			GameLink link = new GameLink(firstPort) { speed = 1f, draw = true, mapCommand = mapCommand };
			LoadOrCalibrate(link);
			Show(link, route, folder, args.Count > 3 ? args[3] : null);
			return;
		}

		string brainFile = args.Count > 3 ? args[3] : Tracks.StartingBrain(folder);
		NN start = brainFile != null && File.Exists(brainFile) ? Program.LoadBrain(brainFile) : null;
		if(start == null && brainFile != null && File.Exists(brainFile))
			Console.WriteLine("{0} was made for different inputs or outputs; starting from random brains", brainFile);
		else if(start == null && brainFile != null)
			Console.WriteLine("no {0}; starting from random brains", brainFile);
		if(start != null) Console.WriteLine("starting from {0}", brainFile);

		LoadOrCalibrate(links[0]);

		if(mode == "drive")
		{
			if(start == null) { Console.WriteLine("no brain file to drive with"); return; }
			// with the band and speeds saved beside the brain, if there are any
			Band driveBand;
			SpeedProfile speeds;
			InputsFor(brainFile, route, folder, out driveBand, out speeds);
			Route driveMyth = MythLine(RecordFor(folder, route, false));
			while(true) Console.WriteLine(Describe(RunOne(links[0], start, route, route, speeds, driveBand, driveMyth, Myth.Mode.Normal)));
		}
		showWindow = show;
		if(show)
		{
			// The show window is the one after the training windows.
			GameLink showLink = new GameLink(GameLink.BasePort + windows) { speed = 1f, draw = true, mapCommand = mapCommand };
			Thread showThread = new Thread(() => Show(showLink, route, folder, null)) { IsBackground = true };
			showThread.Start();
		}
		Train(links, route, folder, start, followBest ? Tracks.BestLine(folder) : null, followMargin);
	}

	// TMInterface's command that loads a map, for --map: the map's file under the game's
	// Tracks\Challenges folder. TMInterface splits a command at its spaces, so a name
	// with one in it goes in quotes, such as "My Challenges\Long Test.Challenge.Gbx".
	static string MapCommand(string map)
	{
		if(map == null) return null;
		map = map.Trim().Trim('"');
		return map.Contains(' ') ? "map \"" + map + "\"" : "map " + map;
	}

	// Saves a brain with the band and speeds it drove with beside it (see TrackHistory),
	// all written under other names first so the show window never reads half a file.
	public static void SaveWithInputs(NN brain, string path, Band band, SpeedProfile speeds, float routeLength)
	{
		Band.SaveFile(band, TrackHistory.BandFile(path));
		if(speeds != null) speeds.Save(TrackHistory.SpeedsFile(path), routeLength);
		else File.WriteAllText(TrackHistory.SpeedsFile(path), "none\n");
		string tmp = path + ".tmp";
		brain.Save(tmp);
		File.Move(tmp, path, true);
	}

	// The band and speeds to drive a brain with: those saved beside it, or else the
	// track's current ones. True if the brain had its own.
	static bool InputsFor(string brainFile, Route route, string folder, out Band band, out SpeedProfile speeds)
	{
		string bandFile = brainFile != null ? TrackHistory.BandFile(brainFile) : null;
		string speedsFile = brainFile != null ? TrackHistory.SpeedsFile(brainFile) : null;
		bool own = bandFile != null && File.Exists(bandFile);
		band = own ? Band.LoadFile(bandFile) : Band.Load(folder, route);
		speeds = SpeedProfile.Load(speedsFile != null && File.Exists(speedsFile) ? speedsFile : Tracks.Speeds(folder), route.length);
		return own;
	}

	// The show window: plays the fastest run kept in the track's replays folder back,
	// over and over, at normal speed with the game drawing, so you can watch the best
	// run in the real game as it was driven (see Playback.cs). When training saves a
	// faster run, the window switches to it at the start of its next run. The first time
	// it plays a run, it starts the race for real and has the game save its own replay
	// of it (see "replays" below).
	//
	// Before the track has a run to play back, it drives the newest brain in the
	// track's brains folder instead, which may not drive as it did in training (see
	// "Runs that don't repeat" in the README). Given a brain file, it drives that one;
	// given a run file, it plays that one back.
	// Each brain drives with the band and speeds it drove its best run with, saved
	// beside it. A brain saved before brains kept them would get today's band, which
	// can make it crash; while the newest saved brain is one of those, the window
	// drives each generation's best (game_best.brain, saved with its band) instead.
	static void Show(GameLink link, Route route, string folder, string brainFile)
	{
		WorldRecord record = RecordFor(folder, route, false);
		Route mythLine = MythLine(record);
		string bestLineFile = Tracks.BestLine(folder);
		string current = Tracks.Brain(folder);
		string showing = null;
		NN brain = null;
		bool waited = false;
		Recording run = null;
		int replayTries = 0;
		while(true)
		{
			// A run to play back: the one named, or else the fastest kept with the replays.
			string runFile = brainFile;
			if(brainFile == null) Recording.Fastest(Path.Combine(folder, ReplayFolder), Recording.Ending, out runFile);
			else if(!brainFile.EndsWith(Recording.Ending, StringComparison.OrdinalIgnoreCase)) runFile = null;
			if(runFile != null)
			{
				if(runFile != showing)
				{
					Recording loaded = null;
					try { loaded = Recording.Load(runFile); }
					catch(Exception e) when(e is IOException || e is FormatException) { }
					if(loaded == null && run == null) { HoldAtStart(link); continue; }
					if(loaded != null)
					{
						run = loaded;
						showing = runFile;
						replayTries = 0;
						lock(consoleLock) Console.WriteLine("show (port {0}): now playing back {1}, the run as it was driven ({2:0.000}s)", link.port, runFile, run.time);
					}
				}
				// The game's own replay of the run, if it isn't kept yet: from a real start.
				string gameReplay = Recording.ReplayFor(showing);
				bool make = !File.Exists(gameReplay) && replayTries < ReplayTries;
				Route line = File.Exists(bestLineFile) ? Route.Load(bestLineFile) : route;
				Result played = PlayBack(link, run, route, line, make);
				bool same = played.finished && Math.Abs(played.time - run.time) < 0.0005f && played.leftAt < 0;
				string kept = null;
				if(make)
				{
					replayTries++;
					if(same) kept = SaveGameReplay(link, Path.GetFileName(gameReplay), Path.GetDirectoryName(gameReplay));
					else kept = string.Format("replay: the game's replay of this run wasn't saved, since the run came out differently from a real start (try {0} of {1})", replayTries, ReplayTries);
				}
				lock(consoleLock)
				{
					Console.WriteLine("show: {0}: {1}{2}", Path.GetFileName(showing), Describe(played), same ? ", as it was driven"
						: played.leftAt >= 0 ? string.Format(CultureInfo.InvariantCulture, "; it left the recorded run ({0:0.000}s) at {1:0.0}s, so the game didn't drive the same presses the same way", run.time, played.leftAt)
						: string.Format(CultureInfo.InvariantCulture, "; the recorded run took {0:0.000}s", run.time));
					if(kept != null) Console.WriteLine("      " + kept);
					if(record != null) Console.WriteLine("      " + record.Compare(route, played.memory.Times, played.memory.along, played.finished ? played.time : float.NaN));
				}
				continue;
			}
			run = null;

			string newest = brainFile ?? new TrackHistory(folder).Newest();
			bool latest = brainFile == null && newest != null && !File.Exists(TrackHistory.BandFile(newest))
				&& File.Exists(current) && File.Exists(TrackHistory.BandFile(current));
			string file = latest ? current : newest;
			if(file == null)
			{
				if(!waited) lock(consoleLock) Console.WriteLine("show (port {0}): waiting for the first best brain in {1}", link.port, Path.Combine(folder, TrackHistory.BrainFolder));
				waited = true;
				for(int i = 0; i < 100; i++) HoldAtStart(link);   // keeps the window answered while it waits
				continue;
			}
			if(file != showing || latest)   // game_best.brain changes every generation
			{
				NN loaded = null;
				try { loaded = Program.LoadBrain(file); }
				catch(Exception) { }   // being written: keep the one before
				if(loaded == null && brain == null) { HoldAtStart(link); continue; }
				if(loaded != null) brain = loaded;
				if(file != showing)
					lock(consoleLock) Console.WriteLine(latest
						? "show (port {0}): the newest saved brain, {2}, was saved before brains kept their band, and may crash with today's; driving each generation's best ({1}) instead until a new best is saved"
						: "show (port {0}): now driving {1}{3}", link.port, file, Path.GetFileName(newest ?? ""),
						File.Exists(TrackHistory.BandFile(file)) ? ", with the band and speeds it was trained with"
						: " (saved before brains kept their band: it gets today's band and speeds, and may not drive as it did)");
				showing = file;
			}
			Route gradeLine = File.Exists(bestLineFile) ? Route.Load(bestLineFile) : route;
			Band showBand;
			SpeedProfile showSpeeds;
			InputsFor(showing, route, folder, out showBand, out showSpeeds);
			Result r = RunOne(link, brain, route, gradeLine, showSpeeds, showBand, mythLine, Myth.Mode.Normal);
			lock(consoleLock)
			{
				Console.WriteLine("show: {0}: {1}", latest ? "this generation's best" : Path.GetFileName(showing), Describe(r));
				if(record != null) Console.WriteLine("      " + record.Compare(route, r.memory.Times, r.memory.along, r.finished ? r.time : float.NaN));
			}
		}
	}

	// Opens game windows through TMLoader, each with the plugin on its own port.
	static void Launch(int windows, string profile, int firstPort)
	{
		InstallPlugin();
		string loader = Environment.GetEnvironmentVariable("TMNN_TMLOADER")
			?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TMLoader", "TMLoader.exe");
		if(!File.Exists(loader))
		{
			Console.WriteLine("no TMLoader at {0}. Install TrackMania ModLoader, or set TMNN_TMLOADER to TMLoader.exe's path.", loader);
			return;
		}
		for(int i = 0; i < windows; i++)
		{
			int port = firstPort + i;
			string arguments = "run TmForever \"" + profile + "\" /configstring=\"set tmnn_port " + port + "\"";
			Process.Start(new ProcessStartInfo(loader, arguments) { UseShellExecute = false });
			Console.WriteLine("window {0}: port {1}", i + 1, port);
			Thread.Sleep(3000);
		}
		Console.WriteLine("In each window, pick your profile and load the map (or pass --map to train).");
	}

	// Copies the plugin into TMInterface's plugin folder when it's missing or changed.
	// The folder is made if TMInterface hasn't run yet, so the plugin is there the first time it does.
	static void InstallPlugin()
	{
		if(!File.Exists(PluginFile)) return;
		// A test on other ports (TMNN_PORT) talks to a fake game, so it must never
		// replace the plugin the real game windows are running.
		if(Environment.GetEnvironmentVariable("TMNN_PORT") != null) return;
		string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TMInterface", "Plugins");
		string target = Path.Combine(dir, PluginFile);
		string text = File.ReadAllText(PluginFile);
		if(File.Exists(target) && File.ReadAllText(target) == text) return;
		Directory.CreateDirectory(dir);
		File.WriteAllText(target, text);
		Console.WriteLine("installed the plugin to {0}", target);
	}

	// You drive one run; every 2 m of it becomes the racing line.
	static void Record(GameLink link, string routeFile)
	{
		Console.WriteLine("Drive one clean run to the finish. Restarting starts the recording over.");
		List<float> xs = new List<float>(), zs = new List<float>(), cps = new List<float>();
		int lastTime = 0, lastCp = 0;
		float length = 0;
		while(true)
		{
			GameStep s;
			try { s = link.Next(); }
			catch(RunLost) { continue; }

			if(s.raceTime < lastTime - 500 && xs.Count > 0)
			{
				Console.WriteLine("restarted, recording again");
				xs.Clear(); zs.Clear(); cps.Clear();
				length = 0; lastCp = 0;
			}
			lastTime = s.raceTime;

			if(xs.Count == 0 || Route.Dist(xs[xs.Count - 1], zs[zs.Count - 1], s.x, s.z) >= 2f)
			{
				if(xs.Count > 0) length += Route.Dist(xs[xs.Count - 1], zs[zs.Count - 1], s.x, s.z);
				xs.Add(s.x); zs.Add(s.z);
			}
			if(s.checkpoints > lastCp)
			{
				cps.Add(length);
				lastCp = s.checkpoints;
				Console.WriteLine("checkpoint {0} at {1:0} m", lastCp, length);
			}
			if(s.finished && xs.Count > 10)
			{
				Route r = new Route(xs, zs, false);
				r.checkpoints = cps;
				r.lapTime = s.finishTime / 1000f;
				Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(routeFile)));
				r.Save(routeFile);
				link.Pass();
				Console.WriteLine("saved {0}: {1:0} m, {2} points, {3} checkpoints, your time {4:0.00}s",
					Path.GetFullPath(routeFile), r.length, r.Count, cps.Count, s.finishTime / 1000f);
				return;
			}
			link.Pass();
		}
	}

	// Which way is forward and which is right: the car drives straight for a moment
	// (forward = the axis that points where it moves), then turns right.
	static void LoadOrCalibrate(GameLink link)
	{
		if(File.Exists(AxesFile))
		{
			string[] parts = File.ReadAllText(AxesFile).Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
			if(parts.Length == 2 && int.TryParse(parts[0], out forwardAxis) && int.TryParse(parts[1], out side)
				&& forwardAxis >= 0 && forwardAxis < GameStep.AxisCount && (side == 1 || side == -1))
				return;
		}

		Console.WriteLine("calibrating: the car drives straight for a second, then turns right");
		while(true)
		{
			try
			{
				GameStep s = FreshRun(link);
				Controls c = new Controls();
				c.Gas = true;
				while(s.Time < 1.2f) { link.Drive(c); s = link.Next(); }

				float speed = s.Speed;
				if(speed < 3f)
				{
					Console.WriteLine("the car didn't move ({0:0.0} m/s); trying again (is the start blocked?)", speed);
					continue;
				}
				float mx = s.vx / speed, mz = s.vz / speed;
				int best = 0;
				float bestDot = -2;
				for(int i = 0; i < GameStep.AxisCount; i++)
				{
					float ax, az;
					s.Axis(i, out ax, out az);
					float dot = ax * mx + az * mz;
					if(dot > bestDot) { bestDot = dot; best = i; }
				}
				float f0x, f0z;
				s.Axis(best, out f0x, out f0z);

				c.Steer = 1f;
				while(s.Time < 2.2f) { link.Drive(c); s = link.Next(); }
				float f1x, f1z;
				s.Axis(best, out f1x, out f1z);

				// positive cross product = turned toward (-forward z, forward x), i.e. side +1
				float turn = f0x * f1z - f0z * f1x;
				if(bestDot < 0.9f || Math.Abs(turn) < 0.02f)
				{
					Console.WriteLine("calibration unclear (forward match {0:0.00}, turn {1:0.00}); trying again", bestDot, turn);
					continue;
				}
				forwardAxis = best;
				side = turn > 0 ? 1 : -1;
				File.WriteAllText(AxesFile, forwardAxis + " " + side);
				Console.WriteLine("calibrated (forward axis {0}, right side {1}), saved to {2}", forwardAxis, side, AxesFile);
				return;
			}
			catch(RunLost) { }
		}
	}

	// Mirror the sim's view of a route when the game's right side is the other perpendicular.
	public static bool MirrorRoutes()
	{
		if(!File.Exists(AxesFile)) return false;
		string[] parts = File.ReadAllText(AxesFile).Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
		return parts.Length == 2 && parts[1] == "-1";
	}

	// The track's world record, if it has one that starts and finishes where its route
	// does. say: print why a record that doesn't match is left out.
	static WorldRecord RecordFor(string folder, Route route, bool say)
	{
		WorldRecord wr = WorldRecord.Load(folder);
		if(wr == null || wr.Matches(route)) return wr;
		if(say) lock(consoleLock)
			Console.WriteLine("the world record in {0} doesn't start and finish where its route.txt does, so runs aren't compared with it", folder);
		return null;
	}

	// The myth's line: the world record's path, if the track has a matching record and
	// the myth is on.
	static Route MythLine(WorldRecord record)
	{
		return useMyth && record != null ? record.Line() : null;
	}

	// bestLineFile: when set, a generation whose best finish beats the current line's
	// time by followMargin seconds becomes the new racing line, saved to that file.
	static void Train(GameLink[] links, Route route, string folder, NN start, string bestLineFile, float followMargin)
	{
		WorldRecord record = RecordFor(folder, route, true);
		if(useDashboard)
		{
			dash = Dashboard.Start(dashboardPort, folder, route, record);
			if(dash != null)
				Console.WriteLine("dashboard: open {0} in your browser{1}", dash.Url, carLines ? "" : " (each car's result is shown there; --car-lines prints them here too)");
		}
		if(record != null)
			Console.WriteLine("world record: {0:0.000}s by {1} (from {2}); each generation's best is compared with it",
				record.time, record.player, record.folder);
		// The judge's reference when the track has a record: the record's times along the line.
		Pace recordPace = null;
		if(record != null && mutation == Evolution.Mutation.Judged)
		{
			List<float> recordTimes, recordAlong;
			record.Along(route, out recordTimes, out recordAlong);
			recordPace = Pace.FromRun(recordTimes, recordAlong, SpeedBin);
		}
		Console.WriteLine("mutation: {0}{1}", mutation.ToString().ToLowerInvariant(), mutation != Evolution.Mutation.Judged ? ""
			: recordPace != null ? " (sized, with the judge, which compares runs with the world record)"
			: " (sized, with the judge, which compares runs with the best run)");
		if(taught > 0)
		{
			gains = Gains.LoadOrNew(Gains.FileName);
			Console.WriteLine("gains net: {0} (shared by every track); it teaches {1} children a generation", Path.GetFullPath(Gains.FileName), taught);
		}
		TrackHistory history = new TrackHistory(folder);
		Console.WriteLine("saving each new best brain to {0} ({1} generations on this track so far{2})",
			Path.Combine(history.folder, TrackHistory.BrainFolder), history.total,
			history.bestTime < float.MaxValue ? ", best " + history.bestTime.ToString("0.000", CultureInfo.InvariantCulture) + "s" : "");
		replayTrack = new string(Tracks.Name(folder).Select(c => char.IsLetterOrDigit(c) && c < 128 || c == '-' || c == '_' ? c : '_').ToArray());
		string fastestRun;
		replayUnder = Recording.Fastest(Path.Combine(folder, ReplayFolder), Recording.Ending, out fastestRun);
		Console.WriteLine((replayUnder < float.MaxValue
			? "replays: each finish faster than the fastest run kept ({0}s) is saved in {1}, as it was driven"
			: "replays: none kept yet, so the next finish is saved in {1} as it was driven, and after that each faster one")
			+ (showWindow ? "; the show window plays the fastest back and has the game save its own replay of it"
				: "; a show window (--show) plays the fastest back and has the game save its own replay of it"),
			replayUnder.ToString("0.000", CultureInfo.InvariantCulture), Path.Combine(folder, ReplayFolder));
		if(useLeaderboard)
		{
			// This track's own leaderboard, in its own folder: each map has its own.
			float bestAtStart = history.bestTime;
			bool first = true;
			Leaderboard.Keep(folder, b =>
			{
				if(dash != null) dash.SetBoard(b);
				// the place once at the start (later ones come with each new best)
				if(first && bestAtStart < float.MaxValue) Console.WriteLine(b.Describe(bestAtStart));
				first = false;
			});
		}
		else Console.WriteLine("leaderboard: off (--no-leaderboard)");

		// The brains always steer by `route`. Progress, checkpoints and the leash are
		// measured along gradeLine, which --follow-best moves to the fastest run so far.
		Route gradeLine = route;
		if(bestLineFile != null && File.Exists(bestLineFile))
		{
			gradeLine = Route.Load(bestLineFile);
			Console.WriteLine("grading along {0} ({1:0.000}s)", bestLineFile, gradeLine.lapTime);
		}
		float lineTime = gradeLine.lapTime > 0 ? gradeLine.lapTime : float.MaxValue;
		if(bestLineFile != null)
			Console.WriteLine("following the best line: a finish {0:0.00}s faster than the line ({1}) becomes the new line, saved to {2}",
				followMargin, lineTime < float.MaxValue ? lineTime.ToString("0.000", CultureInfo.InvariantCulture) + "s" : "time unknown", bestLineFile);

		NN[] brains;
		if(start != null)
		{
			brains = BreedGame(new[] { start });
		}
		else
		{
			brains = new NN[populationSize];
			for(int i = 0; i < populationSize; i++)
			{
				brains[i] = new NN(Evolution.BrainShape);
				brains[i].Mutate(1f, 1f);
				Controls.StartUnused(brains[i]);   // the newer inputs and the brake output start unused
			}
		}

		Console.WriteLine("big jumps: the last {0} of {1} cars each generation are mutated harder (--big-jumps {2})",
			BigJumps, populationSize, bigJumpShare.ToString("0.##", CultureInfo.InvariantCulture));
		if(explorers > 0)
			Console.WriteLine("exploring: each generation also keeps the best {0} that went {1} m outside the band, or before there is one, {1} m from the best car's path (--explorers, --explore-gap)",
				explorers == 1 ? "car" : explorers + " cars", exploreGap.ToString("0.#", CultureInfo.InvariantCulture));
		Console.WriteLine(Punish.Share > 0
			? "punishments: a finish that lost speed for nothing loses {0} of that time from its score, up to {1}s (--punish {0}; 0 turns it off)"
			: "punishments: off (--punish 0)",
			Punish.Share.ToString("0.##", CultureInfo.InvariantCulture), Punish.MaxSeconds.ToString("0.##", CultureInfo.InvariantCulture));
		Console.WriteLine(Punish.WallSeconds > 0
			? "wall hits: each time a car hits a wall it loses {0}s from its score, up to {1}s a run on this track ({2}s for each km), finished or not (--wall-hit {0}; 0 turns it off)"
			: "wall hits: not punished (--wall-hit 0)",
			Punish.WallSeconds.ToString("0.###", CultureInfo.InvariantCulture), Punish.WallCap(gradeLine.length).ToString("0.#", CultureInfo.InvariantCulture),
			Punish.WallMax.ToString("0.##", CultureInfo.InvariantCulture));

		// The track's fastest different lines and the band they make (see Band.cs).
		// A track with no top_lines.txt yet starts from its best_line.txt and route.txt,
		// those that have a time and qualify (see TopLines.Offer).
		TopLines topLines = TopLines.Load(folder, route);
		topLines.driven = history.bestTime;
		if(topLines.lines.Count == 0)
		{
			foreach(string seed in new[] { Tracks.BestLine(folder), Tracks.Route(folder) })
				if(File.Exists(seed))
				{
					Route line = Route.Load(seed);
					topLines.Offer(line.lapTime, line);
				}
			if(topLines.lines.Count > 0) topLines.Save();
		}
		Band band = topLines.MakeBand();
		Console.WriteLine(band != null ? band.Summary() + " (" + TopLines.FileFor(folder) + ")"
			: "band: none yet; the first finish makes one, in " + TopLines.FileFor(folder));

		Route mythLine = MythLine(record);
		if(mythLine != null)
			Console.WriteLine("myth: the world record's line shows in visions; each brain trusts each {0:0} m of it as it has learned to (--no-myth turns it off{1})",
				Myth.Section, mythTest > 0 ? "; every " + mythTest + " generations the best brain is tested without it and with it shown the whole way" : "");
		else
			Console.WriteLine(useMyth ? "myth: none, since the track has no world record (--game wr)" : "myth: off (--no-myth)");
		Result lastTop = null;      // the best run of the generation before, to check that it repeats
		SpeedProfile lastReference = null;
		Band lastBand = null;
		int repeats = 0, repeatsMatched = 0;
		SearchStats search = new SearchStats(brains[0].shape);
		Console.WriteLine(search.Summary());

		// The best run's speed along the route, which every car compares its own speed
		// with (one of its inputs). It comes from the fastest finish so far, or before
		// anything finishes, from the best run so far.
		SpeedProfile speeds = SpeedProfile.Load(Tracks.Speeds(folder), route.length);
		float speedsFitness = float.MinValue;
		if(speeds != null)
			Console.WriteLine("comparing speeds with the run in {0} ({1})", Tracks.Speeds(folder),
				speeds.lapTime > 0 ? speeds.lapTime.ToString("0.000", CultureInfo.InvariantCulture) + "s" : "did not finish");

		for(int gen = 1; ; gen++)
		{
			Result[] results = new Result[brains.Length];
			int next = -1;
			int busy = links.Length;
			NN[] current = brains;
			foreach(NN b in brains) Myth.Ready(b, route);
			// The myth test: car 1 (the best brain of the generation before) again, with
			// no visions and with the myth shown the whole way.
			bool testing = mythLine != null && mythTest > 0 && gen > 1 && gen % mythTest == 0;
			Myth.Mode[] testModes = testing ? new[] { Myth.Mode.Off, Myth.Mode.Always } : new Myth.Mode[0];
			Result[] tests = new Result[testModes.Length];
			NN[] testBrains = testModes.Select(m => brains[0].Copy()).ToArray();
			int jobs = current.Length + testModes.Length;
			SpeedProfile reference = speeds;
			Band bandNow = band;
			int g = gen;
			int firstBig = FirstBigJump(start, gen);
			Thread[] workers = links.Select(link => new Thread(() =>
			{
				int i;
				while((i = Interlocked.Increment(ref next)) < jobs)
				{
					if(i >= current.Length)
					{
						int t = i - current.Length;
						tests[t] = RunOne(link, testBrains[t], route, gradeLine, reference, bandNow, mythLine, testModes[t]);
						continue;
					}
					results[i] = RunOne(link, current[i], route, gradeLine, reference, bandNow, mythLine, Myth.Mode.Normal, true);
					if(dash != null) dash.Car(g, i, current.Length, link.port, results[i], i >= firstBig);
					if(dash == null || carLines) lock(consoleLock)
						Console.WriteLine("gen {0} car {1,2}/{2} (port {3}): {4}{5}", g, i + 1, current.Length, link.port, Describe(results[i]),
							i >= firstBig ? "  [big jump]" : "");
				}
				// No cars left for this window: keep answering it, holding the car at the
				// start, until the other windows finish. A window left unanswered for
				// 5 seconds drops the connection.
				Interlocked.Decrement(ref busy);
				while(Volatile.Read(ref busy) > 0) HoldAtStart(link);
			})).ToArray();
			foreach(Thread t in workers) t.Start();
			foreach(Thread t in workers) t.Join();

			int[] order = Enumerable.Range(0, brains.Length).OrderByDescending(i => results[i].fitness).ToArray();
			// The generation's best is the best run without technique bonuses or punishments,
			// so neither ever hides a faster finish; they only change which others are kept.
			int fastest = order.OrderByDescending(i => results[i].plain).First();
			order = new[] { fastest }.Concat(order.Where(i => i != fastest)).ToArray();
			SaveWithInputs(brains[order[0]], Tracks.Brain(folder), bandNow, reference, route.length);
			Console.WriteLine("== gen {0} best: {1}  (saved {2}){3}", gen, Describe(results[order[0]]), Tracks.BrainFile,
				order[0] >= firstBig ? "  from a big jump" : "");
			if(firstBig < brains.Length)
			{
				Result[] jumps = results.Skip(firstBig).ToArray();
				Result bestJump = jumps.OrderByDescending(r => r.fitness).First();
				Console.WriteLine("   big jumps: {0} of {1} finished, best {2}", jumps.Count(r => r.finished), jumps.Length, Describe(bestJump));
			}
			Result[] gained = results.Where(r => r.techGain > 0).ToArray();
			if(gained.Length > 0)
			{
				Result most = gained.OrderByDescending(r => r.techGain).First();
				int kept = order.Take(eliteCount).Count(i => results[i].techGain > 0);
				Console.WriteLine("   techniques: {0} of {1} finishers gained time with them ({2}); the most {3:0.000}s ({4}); {5} of the {6} kept",
					gained.Length, results.Count(r => r.finished),
					string.Join(", ", gained.SelectMany(r => r.techUsed.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
						.GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key + " " + g.Count())),
					most.techGain, most.techUsed, kept, eliteCount);
			}
			Result[] punished = results.Where(r => r.punished > 0).ToArray();
			if(punished.Length > 0)
			{
				Result bestRun = results[order[0]];
				Console.WriteLine("   punished: {0} of {1} finishers lost speed for nothing, {2:0.00}s each on average; {3} of the {4} kept; the best run lost {5}",
					punished.Length, results.Count(r => r.finished), punished.Average(r => r.wasted),
					order.Take(eliteCount).Count(i => results[i].punished > 0), eliteCount,
					bestRun.wasted > 0 ? string.Format(CultureInfo.InvariantCulture, "{0:0.00}s in {1}, the most from {2:0} m to {3:0} m ({4:0.00}s)",
						bestRun.wasted, bestRun.wastedPlaces == 1 ? "1 place" : bestRun.wastedPlaces + " places",
						bestRun.wastedWorst.from, bestRun.wastedWorst.to, bestRun.wastedWorst.seconds) : "none");
			}
			if(Punish.WallSeconds > 0 && results.Any(r => r.saysWall))
			{
				Result[] hit = results.Where(r => r.walls.hits > 0).ToArray();
				Console.WriteLine("   walls: {0} of {1} cars hit a wall{2}; the best run hit {3}", hit.Length, results.Length,
					hit.Length == 0 ? "" : string.Format(CultureInfo.InvariantCulture, ", {0:0.0} times each on average; {1} of the {2} kept",
						hit.Average(r => (double)r.walls.hits), order.Take(eliteCount).Count(i => results[i].walls.hits > 0), eliteCount),
					results[order[0]].walls.Describe());
			}
			else if(Punish.WallSeconds > 0 && !wallsSaid)
			{
				wallsSaid = true;
				Console.WriteLine("   walls: the plugin in the game windows doesn't say when a car touches a wall (1.3 and newer do), so no wall hits are counted");
			}
			foreach(NN b in brains) search.Add(b);
			search.Save();
			Console.WriteLine("   " + search.Summary());

			Result top = results[order[0]];

			// Car 1 is the best brain of the generation before, unchanged. The game
			// should drive it the same way again; if it doesn't, a time is luck. (Not
			// checked after the speed reference or the band changed, since they are
			// among the brain's inputs, so it may rightly drive differently.)
			bool? repeated = null;
			if(lastTop != null && reference == lastReference && bandNow == lastBand)
			{
				Result again = results[0];
				bool same = again.finished == lastTop.finished && Math.Abs(again.time - lastTop.time) < 0.0005f
					&& again.why == lastTop.why;
				// its trust in the myth changes what it sees, so a run after a lesson may differ
				if(again.myth != null && lastTop.myth != null && again.myth.trustKey != lastTop.myth.trustKey) same = true;
				repeats++;
				repeated = same;
				if(same) repeatsMatched++;
				else Console.WriteLine("   repeat: last generation's best drove {0} this time, against {1} then ({2} of {3} repeats matched this run). See \"Runs that don't repeat\" in the README.",
					Describe(again), Describe(lastTop), repeatsMatched, repeats);
			}
			lastTop = top;
			lastReference = reference;
			lastBand = bandNow;

			if(record != null)
				Console.WriteLine("   " + record.Compare(route, top.memory.Times, top.memory.along, top.finished ? top.time : float.NaN));
			bool fasterFinish = top.finished && (speeds == null || speeds.lapTime <= 0 || top.time < speeds.lapTime);
			bool betterTry = !top.finished && (speeds == null || speeds.lapTime <= 0) && top.plain > speedsFitness;
			if(fasterFinish || betterTry)
			{
				SpeedProfile p = SpeedProfile.FromRun(top.memory, SpeedBin);
				if(p != null)
				{
					p.lapTime = top.finished ? top.time : 0;
					speeds = p;
					speedsFitness = top.plain;
					speeds.Save(Tracks.Speeds(folder), route.length);
				}
			}
			bool newLine = false;
			if(bestLineFile != null && top.finished && top.time < lineTime - followMargin && top.pathX.Count > 10)
			{
				newLine = true;
				gradeLine = Route.FromDrive(top.pathX, top.pathZ, top.pathCheckpoints, top.time);
				gradeLine.Save(bestLineFile);
				lineTime = top.time;
				Console.WriteLine("== new best line: gen {0}'s best ({1:0.000}s, {2:0} m), saved to {3}. From the next generation on, runs are graded along it.",
					gen, top.time, gradeLine.length, bestLineFile);
			}

			string saved = history.Generation(brains[order[0]], top, bandNow, reference, route.length);
			if(saved != null)
			{
				Console.WriteLine("== new best on this track, saved to {0}", saved);
				Leaderboard board = Leaderboard.Current;
				if(board != null && board.Count > 0) Console.WriteLine("   " + board.Describe(history.bestTime));
			}
			if(top.replay != null)
			{
				string runFile = Path.Combine(folder, ReplayFolder, top.replay);
				top.driven.Save(runFile);
				Console.WriteLine("   replay: this run is saved as {0}, as it was driven{1}", runFile, showWindow ? "; the show window plays it back next" : "");
			}

			// The myth's lessons: each brain's trust changes with how its run went, before
			// the next generation is copied from the kept ones.
			int believed = 0, doubted = 0;
			if(mythLine != null)
				for(int i = 0; i < brains.Length; i++)
				{
					int b, d;
					Myth.Learn(brains[i], route, results[i], out b, out d);
					believed += b;
					doubted += d;
				}

			List<NN> elites = order.Take(eliteCount).Select(i => brains[i]).ToList();
			List<Dashboard.Explorer> picks = PickExplorers(results, order, eliteCount, explorers, exploreGap, route, bandNow);
			foreach(Dashboard.Explorer e in picks) elites.Add(brains[e.index]);
			if(mythLine != null)
			{
				Console.WriteLine("   " + Myth.Summary(results, elites, believed, doubted));
				if(testing)
					Console.WriteLine("   myth test: last generation's best drove {0} as usual, {1} with no visions, {2} seeing the myth the whole way",
						Describe(results[0]), Describe(tests[0]), Describe(tests[1]));
			}
			// The run each kept brain just drove, for sizing its children's mutations and for its lessons.
			List<Result> eliteRuns = order.Take(eliteCount).Select(i => results[i]).Concat(picks.Select(e => results[e.index])).ToList();
			NN.PerWeight[] sizes = null;
			if(mutation != Evolution.Mutation.Plain)
			{
				Pace judgeBy = recordPace ?? (speeds != null ? Pace.FromSpeeds(speeds) : null);
				sizes = eliteRuns.Select((r, e) => Sizing.For(elites[e], r.memory.saw, mutation != Evolution.Mutation.Judged ? null
					: Judge.Keep(Judge.Lost(r.memory, r.finished, judgeBy, Judge.AheadMeters, SpeedBin)))).ToArray();
			}
			if(gains != null) foreach(Result r in results) gains.Study(r.memory, r.finished, 1f);
			brains = BreedGame(elites.ToArray(), sizes);
			if(gains != null)
			{
				// The taught children take the places just before the big jumps.
				bool[] wasTaught = gains.TeachChildren(brains, elites.ToArray(), eliteRuns.Select(r => r.memory).ToArray(),
					populationSize - BigJumps - taught, taught);
				gains.Save(Gains.FileName);
				Console.WriteLine("   gains net: {0} moments studied since it was loaded; {1} children taught for the next generation",
					gains.studied, wasTaught.Count(w => w));
			}

			// This generation's finishes join the top lines (after the explorers were
			// picked against the band from before them).
			bool linesChanged = false;
			foreach(Result r in results.Where(r => r.finished && r.pathX.Count > 10).OrderBy(r => r.time))
				linesChanged |= topLines.Offer(r.time, Route.FromDrive(r.pathX, r.pathZ, r.pathCheckpoints, r.time));
			if(linesChanged)
			{
				topLines.Save();
				band = topLines.MakeBand();
				Console.WriteLine("   new " + band.Summary());
			}
			if(dash != null)
				dash.Generation(history.total, gen, results, order, firstBig, picks, repeated, saved != null, newLine, history.bestTime,
					route, gradeLine, topLines, band, speeds, mythLine != null ? brains[order[0]] : null, elites, believed, doubted, testing ? tests : null);
		}
	}

	// The explorers: the best cars, after the elites, that went at least `gap`
	// meters outside the band somewhere (or, with no band yet, that strayed `gap`
	// from the best car's path), and as far from each other explorer's path.
	// They are kept for breeding even though they were slower, so a different way
	// through a corner survives long enough to be tuned, rather than losing to the
	// best lines' small variations every time. If the best car finished, only
	// finishers count. Prints a line saying which were kept.
	static List<Dashboard.Explorer> PickExplorers(Result[] results, int[] order, int keep, int count, float gap, Route route, Band band)
	{
		List<Dashboard.Explorer> picked = new List<Dashboard.Explorer>();
		Result top = results[order[0]];
		if(count <= 0 || top.pathX.Count < 10) return picked;
		CultureInfo inv = CultureInfo.InvariantCulture;
		// The paths a new explorer must be `gap` from: the best car's when there is no
		// band, and the explorers' picked so far.
		List<Route> paths = new List<Route>();
		if(band == null) paths.Add(Route.FromDrive(top.pathX, top.pathZ, top.pathCheckpoints, top.time));
		for(int k = keep; k < order.Length && picked.Count < count; k++)
		{
			Result r = results[order[k]];
			if(top.finished && !r.finished) continue;
			if(r.pathX.Count < 10) continue;
			float at, strayed = band != null ? band.Outside(route, r.pathX, r.pathZ, out at) : PathGap(paths[0], r, out at);
			if(strayed < gap) continue;
			float ignored;
			if(paths.Skip(band == null ? 1 : 0).Any(p => PathGap(p, r, out ignored) < gap)) continue;
			picked.Add(new Dashboard.Explorer { index = order[k], strayed = strayed, at = at, outsideBand = band != null });
			paths.Add(Route.FromDrive(r.pathX, r.pathZ, r.pathCheckpoints, r.time));
			Console.WriteLine(band != null
				? "   exploring: car {0} ({1}) went up to {2} m outside the band, at {3} m along the route; kept for breeding"
				: "   exploring: car {0} ({1}) went up to {2} m from the best car's path, at {3} m along it; kept for breeding",
				order[k] + 1, Describe(r), strayed.ToString("0.0", inv), at.ToString("0", inv));
		}
		if(picked.Count == 0)
			Console.WriteLine(band != null ? "   exploring: no {0} went {1} m outside the band" : "   exploring: no {0} strayed {1} m from the best car's path",
				top.finished ? "finisher" : "car", gap.ToString("0.#", inv));
		return picked;
	}

	// The farthest a run got from a path (a line through another run's positions,
	// one point every 2 m), and how far along that path it was. The search for the
	// nearest point stays within 60 m back and 120 m ahead of the last one, so a
	// path that comes back near itself isn't mistaken for a later part.
	static float PathGap(Route path, Result run, out float at)
	{
		at = 0;
		float worst = 0;
		int j = 0;
		for(int k = 0; k < run.pathX.Count; k += 5)   // every 100 ms
		{
			float px = run.pathX[k], pz = run.pathZ[k];
			int from = Math.Max(0, j - 30), to = Math.Min(path.Count - 1, j + 60);
			float d = float.MaxValue;
			int nearest = j;
			for(int m = from; m <= to; m++)
			{
				float dm = Route.Dist(px, pz, path.xs[m], path.ys[m]);
				if(dm < d) { d = dm; nearest = m; }
			}
			j = nearest;
			if(d > worst) { worst = d; at = path.cum[j]; }
		}
		return worst;
	}

	static int BigJumps { get { return Math.Min(populationSize - eliteCount, (int)Math.Round(populationSize * bigJumpShare)); } }

	static NN[] BreedGame(NN[] elites) { return BreedGame(elites, null); }

	// sizes: the size of each weight's nudge for each elite's children (see Sizing.cs), or null.
	static NN[] BreedGame(NN[] elites, NN.PerWeight[] sizes)
	{
		return Evolution.Breed(elites, populationSize, mutationChance, mutationAmount,
			BigJumps, BigJumpChance, BigJumpMin, BigJumpMax, sizes);
	}

	// The big-jump children are the last ones of each generation (cars numbered
	// above this). Unless it was a fresh random start, where every brain is new.
	static int FirstBigJump(NN start, int gen) { return start == null && gen == 1 ? int.MaxValue : populationSize - BigJumps; }

	public class Result
	{
		public bool finished;
		public float time, distance, fitness, routeLength;
		public float plain;                                           // its score before technique bonuses and punishments
		public string why = "";
		// where the car was every 20 ms, and how many checkpoints it had passed (for --follow-best)
		public List<float> pathX = new List<float>(), pathZ = new List<float>();
		public List<int> pathCheckpoints = new List<int>();
		public DriveMemory memory = new DriveMemory();                // its speeds along the route and its braking
		public Myth.Run myth;                                         // its visions and its time in the myth's shadow (null: no myth)
		public float techGain, techBonus;                             // seconds its techniques gained on the best run, and its bonus (see Techniques)
		public string techUsed = "";                                  // the techniques on the stretches that gained
		public float wasted, punished;                                // seconds it lost to speed given up for nothing, and its punishment (see Punish)
		public int wastedPlaces;                                      // in how many stretches
		public Punish.Stretch wastedWorst;                            // and the one that cost the most
		public Punish.Walls walls = new Punish.Walls();               // its wall hits, and where
		public float wallPunished;                                    // their punishment, in seconds of finish time
		public bool saysWall;                                         // the plugin said whether the car touched a wall (1.3 and newer)
		public string replay;                                         // the run file it is to be saved as (null: it isn't; see ClaimReplay)
		public Recording driven = new Recording();                    // what the car was given at every step, to play the run back (see Playback.cs)
		public float leftAt = -1f;                                    // a run played back: the race time it left the recorded run at (-1: it didn't)
	}

	public static string Describe(Result r)
	{
		if(r.finished) return "FINISHED " + r.time.ToString("0.000") + "s";
		return (100 * r.distance / r.routeLength).ToString("0") + "% (" + r.why + " at " + r.time.ToString("0.0") + "s)";
	}

	// --- replays -----------------------------------------------------------------------

	// A track's first finish, and after that each finish faster than the fastest kept,
	// is saved as it was driven: what the car was given at each step, in the track's
	// replays folder (see Playback.cs). So a track always has a run to show once a car
	// has finished it, also when its best time was driven before runs were saved.
	// Training's windows only write that file, so nothing here slows them.
	//
	// The show window plays the fastest of them back, and the first time it does, it has
	// the game save its own replay of the run (TMInterface's save_replay, in 2.2.0 and
	// newer), which the game puts with its other replays; a copy goes beside the run
	// file. For that the run is played back from a real start of the race. The game's
	// recorder runs on from a window's last real start, through every rewind to the
	// start (see Restart in the plugin), so a replay saved after rewinds holds every run
	// since: from a training window after a day, 191 MB, and the window stopped for
	// over ten seconds to write it.
	public const string ReplayFolder = "replays";
	public const int ReplayTries = 3;            // real starts tried for one run's replay before the show window gives up on it
	static string replayTrack;                   // the track's name in the files' names (null: no replays)
	static float replayUnder = float.MaxValue;   // the fastest run kept so far: a faster finish is saved
	static bool showWindow;                      // training has a show window (--show)
	static readonly object replayLock = new object();

	// The run file's name for a finish that beat every run kept so far, or null if it
	// didn't. Several cars of one generation can each do that in turn; the generation's
	// best is the one saved.
	static string ClaimReplay(float time)
	{
		lock(replayLock)
		{
			if(replayTrack == null || time >= replayUnder) return null;
			replayUnder = time;
		}
		return replayTrack + "_" + time.ToString("0.000", CultureInfo.InvariantCulture) + Recording.Ending;
	}

	// Where the game keeps its replays (TMNN_REPLAYS names another folder, for a test).
	static string GameReplays()
	{
		return Environment.GetEnvironmentVariable("TMNN_REPLAYS")
			?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TrackMania", "Tracks", "Replays");
	}

	// Has a window save the game's replay of the run it has just finished, and copies it
	// into a folder. Returns the line to print about it.
	// The game runs the command as the race goes on, so the car is let roll on past the
	// finish, for up to three seconds of race time, until the file is there.
	static string SaveGameReplay(GameLink link, string name, string keep)
	{
		string root = GameReplays(), found = null;
		DateTime asked = DateTime.UtcNow;
		link.Command("save_replay " + name);
		try
		{
			for(int step = 0; step < 150 && found == null; step++)
			{
				link.Drive(0, false, false);
				link.Next();
				if(step % 5 != 0 || !Directory.Exists(root)) continue;
				try
				{
					found = Directory.GetFiles(root, name + "*", SearchOption.AllDirectories)
						.Where(f => File.GetLastWriteTimeUtc(f) >= asked.AddSeconds(-2)).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
				}
				catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { }
			}
		}
		catch(RunLost) { }
		if(found == null)
			return "replay: the game was asked to save " + name + ", but it isn't under " + root
				+ ". Saving replays needs TMInterface 2.2.0 or newer; the game's console (the ~ key) shows what save_replay answered.";
		for(int tries = 0; tries < 10; tries++)   // the game may still be writing it
		{
			try
			{
				Thread.Sleep(100);
				Directory.CreateDirectory(keep);
				string copy = Path.Combine(keep, name);
				File.Copy(found, copy, true);
				if(new FileInfo(copy).Length > 0)
					return "replay: the game saved its replay of this run as " + found + "; a copy is " + copy;
			}
			catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) { }
		}
		return "replay: the game saved its replay of this run as " + found + " (it couldn't be copied to the track's folder)";
	}

	// Answers one step with a restart, so an idle window waits at the start.
	static void HoldAtStart(GameLink link)
	{
		try
		{
			if(!link.HasUnanswered) link.Next();
			link.Restart();
			link.Next();
		}
		catch(RunLost) { }
	}

	// Restarts the run and returns its first step.
	static GameStep FreshRun(GameLink link)
	{
		GameStep s;
		if(!link.HasUnanswered) link.Next();
		for(int tries = 1; ; tries++)
		{
			link.Restart();
			s = link.Next();
			if(s.raceTime <= 40 && !s.finished) return s;
			if(tries % 50 == 0) Console.WriteLine("port {0}: the run won't restart (race time still {1:0.0}s)", link.port, s.Time);
		}
	}

	// Lets one brain drive until it finishes, stalls, or gets lost.
	// The brain steers by `route` (its inputs are measured from it). Progress, the
	// checkpoint cap and the time limit use gradeLine; usually the two are the same line.
	// A car is lost only when it is MaxOffRoute from both lines.
	// reference is the best run's speed along `route` (null if there is none yet), band
	// the track's band (null if there is none yet), mythLine the myth's line (null: no
	// myth) and mode how it shows (see Myth).
	// The track's blocks, for the rays (null: none, and the rays read 0).
	static TrackBlocks rayBlocks;

	// replays: a finish faster than every run kept is to be saved as it was driven (training's runs only).
	public static Result RunOne(GameLink link, NN brain, Route route, Route gradeLine, SpeedProfile reference, Band band,
		Route mythLine, Myth.Mode mode, bool replays = false)
	{
		// one second per 20 m, at least 30 s: about four times a good lap
		float timeLimit = Math.Max(30f, gradeLine.length / 20f);

		while(true)
		{
			try
			{
				GameStep s = FreshRun(link);
				Result r = new Result();
				r.routeLength = gradeLine.length;
				if(mythLine != null)
				{
					Myth.Ready(brain, route);
					r.myth = new Myth.Run(mythLine, route, brain.trust, mode);
				}
				int seg = -1, gseg = -1;
				float qx, qy, gx, gy;
				route.Locate(s.x, s.z, ref seg, out qx, out qy);
				float startS = gradeLine.Locate(s.x, s.z, ref gseg, out gx, out gy);
				float best = 0, lastProgressTime = 0, lastPos = 0;
				Techniques.Watch watch = new Techniques.Watch();

				Controls last = new Controls();
				while(true)
				{
					r.pathX.Add(s.x);
					r.pathZ.Add(s.z);
					r.pathCheckpoints.Add(s.checkpoints);

					if(s.finished)
					{
						r.finished = true;
						r.time = s.finishTime / 1000f;
						r.driven.time = r.time;
						if(replays) r.replay = ClaimReplay(r.time);
						break;
					}

					float pos = route.Locate(s.x, s.z, ref seg, out qx, out qy);
					r.saysWall |= s.SaysWall;
					r.walls.Step(s.Time, pos, s.Speed, s.Wall);
					r.distance = gradeLine.Locate(s.x, s.z, ref gseg, out gx, out gy) - startS;
					// No credit past a checkpoint the car hasn't passed: skipping one
					// means the finish won't count, so that progress is worthless.
					if(s.checkpoints < gradeLine.checkpoints.Count)
						r.distance = Math.Min(r.distance, gradeLine.checkpoints[s.checkpoints] + 15f);
					r.time = s.Time;
					if(r.distance > best + 1f)
					{
						best = r.distance;
						lastProgressTime = s.Time;
					}

					if(Math.Min(Route.Dist(s.x, s.z, qx, qy), Route.Dist(s.x, s.z, gx, gy)) > MaxOffRoute) { r.why = "off the line"; break; }
					if(s.Time - lastProgressTime > StallTime) { r.why = "stalled"; break; }
					if(s.Time > timeLimit) { r.why = "time limit"; break; }

					float fx, fz;
					s.Axis(forwardAxis, out fx, out fz);
					float rx = -fz * side, rz = fx * side;
					float sideways = s.vx * rx + s.vz * rz;
					float[] vision = r.myth != null ? r.myth.See(s.Time, pos, s.x, s.z, fx, fz, rx, rz) : null;
					GameStep here = s;
					float[] rays = rayBlocks != null ? Sensors.Rays((dx, dz) => rayBlocks.Cast(here.x, here.y, here.z, dx, dz), fx, fz, rx, rz) : null;
					float[] inputs = Sensors.Compute(route, pos, qx, qy, s.x, s.z, fx, fz, rx, rz,
						s.Speed, s.FrontSlip, s.RearSlip, sideways, s.Grounded, s.vy, 1f, r.memory, s.Time, reference, pos, band, vision, rays);
					float[] outputs = brain.Think(inputs);
					last = Controls.FromOutputs(outputs);
					r.memory.Record(s.Time, pos, s.Speed, last.Brake, inputs, outputs);
					watch.Step(s.Time, pos, s.Speed, sideways / Math.Max(s.Speed, 5f), s.FrontSlip, s.RearSlip, s.Grounded, last);
					lastPos = pos;
					r.driven.Add(s.raceTime, GameLink.SteerOf(last), last.Gas, last.Brake, s.x, s.z);
					link.Drive(last);
					s = link.Next();
				}

				r.fitness = Scoring.Fitness(r.finished, Math.Max(r.distance, best), gradeLine.length, r.time, timeLimit, FinishBonus,
					lastProgressTime, TieBreak);
				r.plain = r.fitness;
				// technique rewards: only for finishes, and only for time gained (see Techniques)
				if(r.finished && Techniques.RewardShare > 0)
				{
					watch.End(r.time, lastPos);
					r.techGain = Techniques.Gain(watch.moves, r.memory, reference, out r.techUsed);
					r.techBonus = Techniques.Bonus(r.techGain);
					r.fitness += r.techBonus * FinishBonus;
				}
				// punishments: speed lost for nothing, for a finish once the best run is one too (see Punish)
				if(Punish.Share > 0)
				{
					r.wasted = Punish.Lost(r.memory, r.finished, r.time, reference, 1f, out r.wastedPlaces, out r.wastedWorst);
					r.punished = Punish.Penalty(r.wasted);
					r.fitness = Math.Max(0f, r.fitness - r.punished * FinishBonus);
				}
				// wall hits: every run, finished or not (see Punish)
				if(Punish.WallSeconds > 0 && r.walls.hits > 0)
				{
					r.wallPunished = Punish.WallPenalty(r.walls.hits, r.routeLength);
					r.fitness = Math.Max(0f, r.fitness - r.wallPunished * FinishBonus);
				}
				return r;
			}
			catch(RunLost)
			{
				lock(consoleLock) Console.WriteLine("port {0}: lost the game; this car will run again", link.port);
			}
		}
	}

	// Plays a recorded run back: at each step the car is given what it was given at that
	// race time in the run, so the game drives the run itself again (see Playback.cs).
	// The result says how it came out, and leftAt the race time at which the car was
	// first Recording.Apart from where the recorded run was, if it ever was.
	// realStart: the race is started again for real first, as the Delete key does,
	// instead of rewound (see "replays" above). The window is left at the run's last step.
	public static Result PlayBack(GameLink link, Recording run, Route route, Route gradeLine, bool realStart)
	{
		while(true)
		{
			try
			{
				GameStep s = null;
				if(realStart)
				{
					if(!link.HasUnanswered) link.Next();
					link.StartOver();
					s = link.Next();
					// steps of the race that was given up may still come first
					for(int tries = 0; s != null && (s.finished || s.raceTime > run.ms[0]); tries++)
					{
						if(tries >= 200) { s = null; break; }   // it never started again: rewind instead
						link.Drive(0, false, false);
						s = link.Next();
					}
				}
				if(s == null)
				{
					// A first step after the recorded run's first would make every press late.
					s = FreshRun(link);
					for(int tries = 0; tries < 20 && s.raceTime > run.ms[0]; tries++) s = FreshRun(link);
				}
				Result r = new Result();
				r.routeLength = gradeLine.length;
				int seg = -1, gseg = -1, k = 0;
				float qx, qy, gx, gy;
				float startS = gradeLine.Locate(s.x, s.z, ref gseg, out gx, out gy);
				while(true)
				{
					r.pathX.Add(s.x);
					r.pathZ.Add(s.z);
					r.pathCheckpoints.Add(s.checkpoints);
					if(s.finished)
					{
						r.finished = true;
						r.time = s.finishTime / 1000f;
						break;
					}
					float pos = route.Locate(s.x, s.z, ref seg, out qx, out qy);
					r.distance = gradeLine.Locate(s.x, s.z, ref gseg, out gx, out gy) - startS;
					r.time = s.Time;
					// Before the run's first step nothing was pressed. (A real start has a
					// step at 0 ms, which a rewound run doesn't.)
					if(s.raceTime < run.ms[0]) { link.Drive(0, false, false); s = link.Next(); continue; }
					while(k < run.Count && run.ms[k] < s.raceTime) k++;
					// Past the run's last step and not finished, or a step the run never had.
					if(k >= run.Count || run.ms[k] != s.raceTime)
					{
						r.why = "the recorded run ended";
						if(r.leftAt < 0) r.leftAt = s.Time;
						break;
					}
					if(r.leftAt < 0 && Route.Dist(s.x, s.z, run.x[k], run.z[k]) > Recording.Apart) r.leftAt = s.Time;
					r.memory.Record(s.Time, pos, s.Speed, run.brake[k]);
					link.Drive(run.steer[k], run.gas[k], run.brake[k]);
					s = link.Next();
				}
				return r;
			}
			catch(RunLost)
			{
				lock(consoleLock) Console.WriteLine("port {0}: lost the game; the run will be played back again", link.port);
			}
		}
	}

	static int TakeInt(List<string> args, string name, int fallback)
	{
		string v = TakeString(args, name);
		return v != null ? int.Parse(v) : fallback;
	}

	static float TakeFloat(List<string> args, string name, float fallback)
	{
		string v = TakeString(args, name);
		return v != null ? float.Parse(v, CultureInfo.InvariantCulture) : fallback;
	}

	static string TakeString(List<string> args, string name)
	{
		int at = args.IndexOf(name);
		if(at < 0 || at + 1 >= args.Count) return null;
		string v = args[at + 1];
		args.RemoveRange(at, 2);
		return v;
	}
}
