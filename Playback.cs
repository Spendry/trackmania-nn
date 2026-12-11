using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// One run in the game as it was driven: the steering, gas and brake the car was given
// at every step, and where it was then.
//
// The game is deterministic: the same presses at the same race times, from the same
// start, drive the same run again. So the show window can show a run itself, by giving
// the game its presses again (see GameTrainer.Show and PlayBack), instead of letting
// the brain drive a second time, which can come out differently (see "Runs that don't
// repeat" in the README).
//
// Training saves one of a track's first finish and of each faster one after it (see
// "replays" in Game.cs): tracks/<track>/replays/<track>_<time>s.run.txt. The show
// window plays the fastest back. The first line is "run"
// and the finish time in seconds. Then one line per step: the race time in ms, the
// steering (-65536 to 65536, as it is sent to the game), gas (0/1), brake (0/1), and
// the car's x and z in meters.
public class Recording
{
	public const string Ending = "s.run.txt";

	// A car this far from where the recorded run was at the same race time has left it.
	public const float Apart = 0.25f;   // meters

	public float time;   // the finish time, seconds
	public readonly List<int> ms = new List<int>();      // the race time of each step
	public readonly List<int> steer = new List<int>();
	public readonly List<bool> gas = new List<bool>(), brake = new List<bool>();
	public readonly List<float> x = new List<float>(), z = new List<float>();

	public int Count { get { return ms.Count; } }

	public void Add(int raceTime, int steering, bool gasOn, bool brakeOn, float px, float pz)
	{
		ms.Add(raceTime);
		steer.Add(steering);
		gas.Add(gasOn);
		brake.Add(brakeOn);
		x.Add(px);
		z.Add(pz);
	}

	// The game's own replay of a run, beside its run file: A01-Race_24.650s.run.txt
	// gives A01-Race_24.650s.Replay.Gbx.
	public static string ReplayFor(string runFile)
	{
		return runFile.Substring(0, runFile.Length - Ending.Length) + "s.Replay.Gbx";
	}

	// Written under another name first, so the show window never reads half a file.
	public void Save(string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		List<string> lines = new List<string> { "run " + time.ToString("0.000", inv) };
		for(int i = 0; i < Count; i++)
			lines.Add(string.Join(" ", ms[i].ToString(inv), steer[i].ToString(inv), gas[i] ? "1" : "0", brake[i] ? "1" : "0",
				x[i].ToString("R", inv), z[i].ToString("R", inv)));
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
		string tmp = path + ".tmp";
		File.WriteAllLines(tmp, lines);
		File.Move(tmp, path, true);
	}

	// Null if the file isn't a run file or has no steps.
	public static Recording Load(string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		string[] lines = File.ReadAllLines(path);
		if(lines.Length < 2 || !lines[0].StartsWith("run ")) return null;
		Recording r = new Recording();
		if(!float.TryParse(lines[0].Substring(4).Trim(), NumberStyles.Float, inv, out r.time)) return null;
		foreach(string line in lines.Skip(1))
		{
			string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			if(p.Length < 6) continue;
			r.Add(int.Parse(p[0], inv), int.Parse(p[1], inv), p[2] == "1", p[3] == "1", float.Parse(p[4], inv), float.Parse(p[5], inv));
		}
		return r.Count > 0 ? r : null;
	}

	// The fastest of a folder's files whose names end in a time and `ending`
	// (A01-Race_24.650s.Replay.Gbx, A01-Race_24.650s.run.txt). Returns its time, or
	// float.MaxValue if the folder has none; file is null then.
	public static float Fastest(string folder, string ending, out string file)
	{
		float fastest = float.MaxValue;
		file = null;
		if(!Directory.Exists(folder)) return fastest;
		foreach(string f in Directory.GetFiles(folder, "*" + ending))
		{
			string name = Path.GetFileName(f);
			int end = name.LastIndexOf(ending, StringComparison.OrdinalIgnoreCase);
			int start = end > 0 ? name.LastIndexOf('_', end - 1) : -1;
			float t;
			if(start >= 0 && float.TryParse(name.Substring(start + 1, end - start - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out t)
				&& t > 0 && t < fastest)
			{
				fastest = t;
				file = f;
			}
		}
		return fastest;
	}
}
