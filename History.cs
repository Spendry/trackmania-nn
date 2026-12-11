using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// The best brains of one track, in tracks/<track>/brains/, for the show window
// (see GameTrainer.Show) to drive.
//
// Generations are counted across every training run on the track, since each run
// starts its own count at 1. Whenever a generation's best beats every run before it
// on this track (a faster finish, or before anything finishes, a better score), its
// brain is saved as genNNNNNN_<time>.brain. Only 12 are kept: the first, the 10
// newest, and the one nearest halfway between them. The count and the best so far
// are kept in tracks/<track>/generations.txt.
//
// Beside each brain are the inputs that change as training goes, as they were when
// it drove its best run: the band (genNNNNNN_<time>.band.txt) and the speeds of input
// 14 (genNNNNNN_<time>.speeds.txt). The show window drives a brain with its own, since
// a brain trained with one band can crash with the next.
public class TrackHistory
{
	public const int KeepNewest = 10;
	public const string CountFile = "generations.txt", BrainFolder = "brains";

	public readonly string folder;
	public int total;                            // generations trained on this track so far
	public float bestTime = float.MaxValue;      // fastest finish so far, seconds
	public float bestFitness = float.MinValue;   // best score so far, used until something finishes

	public TrackHistory(string folder)
	{
		this.folder = folder;
		string countPath = Path.Combine(folder, CountFile);
		if(!File.Exists(countPath)) return;
		CultureInfo inv = CultureInfo.InvariantCulture;
		foreach(string line in File.ReadAllLines(countPath))
		{
			string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			if(p.Length < 2) continue;
			if(p[0] == "generations") int.TryParse(p[1], out total);
			if(p[0] == "best_time") float.TryParse(p[1], NumberStyles.Float, inv, out bestTime);
			if(p[0] == "best_score") float.TryParse(p[1], NumberStyles.Float, inv, out bestFitness);
		}
	}

	string Brains { get { return Path.Combine(folder, BrainFolder); } }

	// The files beside a saved brain with the band and speeds it drove with.
	public static string BandFile(string brain) { return Path.ChangeExtension(brain, ".band.txt"); }
	public static string SpeedsFile(string brain) { return Path.ChangeExtension(brain, ".speeds.txt"); }

	// Called once per finished generation with its best brain and run, and the band and
	// speeds it drove with. Returns the file the brain was saved to, or null if it wasn't
	// a new best.
	public string Generation(NN best, GameTrainer.Result run, Band band, SpeedProfile speeds, float routeLength)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		total++;
		bool newBest = run.finished ? run.time < bestTime : bestTime == float.MaxValue && run.plain > bestFitness;
		string saved = null;
		if(newBest)
		{
			if(run.finished) bestTime = run.time;
			bestFitness = Math.Max(bestFitness, run.plain);
			string newest = Newest();
			// The same brain again (a rerun of a kept brain that happened to come in
			// faster) only updates the best time.
			if(newest == null || NN.Load(newest).Fingerprint() != best.Fingerprint())
			{
				Directory.CreateDirectory(Brains);
				string name = "gen" + total.ToString("000000") + "_" + (run.finished ? run.time.ToString("0.000", inv) + "s" : "dnf") + ".brain";
				saved = Path.Combine(Brains, name);
				// with its inputs, before the brain, so they are there when the show window finds it
				GameTrainer.SaveWithInputs(best, saved, band, speeds, routeLength);
				Prune();
			}
		}
		Directory.CreateDirectory(folder);
		List<string> lines = new List<string> { "generations " + total };
		if(bestTime < float.MaxValue) lines.Add("best_time " + bestTime.ToString("0.000", inv));
		if(bestFitness > float.MinValue) lines.Add("best_score " + bestFitness.ToString("R", inv));
		File.WriteAllLines(Path.Combine(folder, CountFile), lines);
		return saved;
	}

	// The saved brains, oldest first.
	public List<string> Saved()
	{
		if(!Directory.Exists(Brains)) return new List<string>();
		return Directory.GetFiles(Brains, "gen*.brain").Where(f => GenerationOf(f) >= 0).OrderBy(GenerationOf).ToList();
	}

	public string Newest()
	{
		List<string> saved = Saved();
		return saved.Count > 0 ? saved[saved.Count - 1] : null;
	}

	// The generation in a file name like gen000123_24.670s.brain.
	public static int GenerationOf(string file)
	{
		string name = Path.GetFileNameWithoutExtension(file);
		int end = name.IndexOf('_');
		int g;
		return name.StartsWith("gen") && int.TryParse(end > 3 ? name.Substring(3, end - 3) : name.Substring(3), out g) ? g : -1;
	}

	// Keeps the first, the newest 10 and the one nearest halfway; deletes the rest.
	void Prune()
	{
		List<string> saved = Saved();
		if(saved.Count <= KeepNewest + 2) return;
		HashSet<string> keep = new HashSet<string>(saved.Skip(saved.Count - KeepNewest)) { saved[0] };
		float half = (GenerationOf(saved[0]) + GenerationOf(saved[saved.Count - 1])) / 2f;
		keep.Add(saved.Where(f => !keep.Contains(f)).OrderBy(f => Math.Abs(GenerationOf(f) - half)).First());
		foreach(string f in saved.Where(f => !keep.Contains(f)))
		{
			File.Delete(f);
			if(File.Exists(BandFile(f))) File.Delete(BandFile(f));
			if(File.Exists(SpeedsFile(f))) File.Delete(SpeedsFile(f));
		}
	}
}
