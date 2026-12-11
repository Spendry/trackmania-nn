using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Window:    dotnet run [-- <track name or route file> [road width m]]
// No window: dotnet run -- --headless [generations] [track seed | mix | track name | route file] [road width m]
//            [--mutation plain|sized|judged] [--taught N] [--seed N]   (see Evolution.Mutation, sized unless given;
//            --taught N has the gains net teach N children a generation, see Gains.cs; a seed makes the run repeat)
// Test:      dotnet run -- --test [brain file]     (20 tracks it never trained on)
// Backprop:  dotnet run -- --backprop-test         (checks NN.Backward, then a network learns with NN.Learn)
// Real game: dotnet run -- --game launch|record|calibrate|train|drive   (TrackMania Nations Forever; see Game.cs)
//
// Keys in the window:
//   Space  fast-forward on/off       N  new random track
//   M      mix: new track every generation
//   S      save best brain           L  load best.brain into a new population
//   R      restart from random brains
static class Program
{
	public const string BrainFile = "best.brain";

	// Loads a brain. One saved before the inputs or outputs grew is widened: the inputs
	// it never had get zero weights, and the outputs it never had start switched off,
	// so it drives as before (see NN.WidenInputs, NN.WidenOutputs and Controls). Null if
	// the file has more inputs or outputs than the program uses.
	public static NN LoadBrain(string file)
	{
		NN brain = NN.Load(file);
		int had = brain.shape[0];
		int outputs = brain.shape[brain.shape.Length - 1];
		if(had > Sensors.InputCount || outputs > Controls.OutputCount) return null;
		if(had < Sensors.InputCount)
		{
			Console.WriteLine("{0} has {1} inputs; giving it the {2} new ones with zero weights, so it drives as before",
				file, had, Sensors.InputCount - had);
			brain = brain.WidenInputs(Sensors.InputCount);
		}
		if(outputs < Controls.OutputCount)
		{
			Console.WriteLine("{0} has {1} outputs; adding the separate brake output, switched off, so it drives as before",
				file, outputs);
			brain = brain.WidenOutputs(Controls.OutputCount, Controls.BrakeOff);
		}
		return brain;
	}

	[STAThread]
	static void Main(string[] args)
	{
		if(args.Length > 0 && args[0] == "--headless")
		{
			string mutation = TakeOption(ref args, "--mutation"), seed = TakeOption(ref args, "--seed");
			string taught = TakeOption(ref args, "--taught"), punish = TakeOption(ref args, "--punish");
			if(seed != null) NN.rng = new Random(int.Parse(seed));
			int gens = args.Length > 1 ? int.Parse(args[1]) : 30;
			string which = args.Length > 2 ? args[2] : "2";
			bool mix = which == "mix";
			Track track = mix ? new Track(2) : PickTrack(which, args.Length > 3 ? args[3] : null);
			RunHeadless(gens, track, mix, mutation, taught != null ? int.Parse(taught) : 0,
				punish != null ? float.Parse(punish, System.Globalization.CultureInfo.InvariantCulture) : 0f);
			return;
		}
		if(args.Length > 0 && args[0] == "--game")
		{
			GameTrainer.Run(args);
			return;
		}
		if(args.Length > 0 && args[0] == "--test")
		{
			RunTest(args.Length > 1 ? args[1] : BrainFile);
			return;
		}
		if(args.Length > 0 && args[0] == "--backprop-test")
		{
			RunBackpropTest();
			return;
		}

		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(false);
		Application.Run(new SimForm(args.Length > 0 ? PickTrack(args[0], args.Length > 1 ? args[1] : null) : new Track(2)));
	}

	public const float DefaultRoadWidth = 20f;   // meters; a guess at a Trackmania road

	// A number is a random track's seed; anything else is a game track, by its name in
	// tracks/ (A01-Race) or the path of a route file.
	static Track PickTrack(string which, string width)
	{
		int seed;
		if(int.TryParse(which, out seed)) return new Track(seed);

		float w = width != null ? float.Parse(width, System.Globalization.CultureInfo.InvariantCulture) : DefaultRoadWidth;
		bool mirror = GameTrainer.MirrorRoutes();
		string folder = Tracks.Find(which);
		string file = folder != null && File.Exists(Tracks.Route(folder)) ? Tracks.Route(folder) : which;
		string name = folder != null ? Tracks.Name(folder) : Path.GetFileName(which);
		return new Track(Route.Load(file), w, mirror, name);
	}

	// Takes "name value" out of the arguments and returns the value, or null if it isn't there.
	static string TakeOption(ref string[] args, string name)
	{
		int at = Array.IndexOf(args, name);
		if(at < 0 || at + 1 >= args.Length) return null;
		string value = args[at + 1];
		args = args.Where((a, i) => i != at && i != at + 1).ToArray();
		return value;
	}

	static void RunHeadless(int gens, Track track, bool mix, string mutation, int taught, float punish)
	{
		Evolution evo = new Evolution(track);
		evo.mixTracks = mix;
		evo.punish = Math.Max(0f, punish);
		if(mutation != null && !Enum.TryParse(mutation, true, out evo.mutation))
		{
			Console.WriteLine("--mutation takes plain, sized or judged");
			return;
		}
		if(taught > 0)
		{
			evo.gains = Gains.LoadOrNew(Gains.FileName);
			evo.taught = taught;
		}
		Console.WriteLine(mix ? "new track every generation" : track.name + ", " + (track.route.length * Track.MetersPerPixel).ToString("0") + " m");
		Console.WriteLine("mutation: {0}{1}", evo.mutation.ToString().ToLowerInvariant(),
			evo.mutation == Evolution.Mutation.Judged ? " (sized, with the judge, which compares runs with the best run)" : "");
		if(evo.punish > 0)
			Console.WriteLine("punishments: a finish that lost speed for nothing loses {0} of that time from its score, up to {1}s",
				evo.punish.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture), Punish.MaxSeconds.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
		Stopwatch sw = Stopwatch.StartNew();
		while(evo.generation <= gens)
		{
			if(evo.Step()) Console.WriteLine(evo.lastSummary);
		}
		evo.bestBrainEver.Save(BrainFile);
		if(evo.gains != null)
		{
			evo.gains.Save(Gains.FileName);
			Console.WriteLine("the gains net studied {0} moments, saved to {1}", evo.gains.studied, Path.GetFullPath(Gains.FileName));
		}
		Console.WriteLine("saved {0} ({1:0.0}s)", Path.GetFullPath(BrainFile), sw.Elapsed.TotalSeconds);
	}

	// Checks backpropagation two ways. First, every slope NN.Backward gives is compared
	// with the slope measured the slow way: nudge that one weight up and down, run the
	// network again, and see how far the output moved. The measuring is done in doubles,
	// so rounding doesn't blur it. Then a network learns, one NN.Learn step at a time,
	// to give the same outputs as another network.
	static void RunBackpropTest()
	{
		System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
		NN.rng = new Random(1);
		int[] shape = Evolution.BrainShape;
		int outputs = shape[shape.Length - 1];
		Func<float[]> randomInputs = () => Enumerable.Range(0, shape[0]).Select(i => NN.RandomRange(-1f, 1f)).ToArray();

		const double nudge = 1e-6;
		int checkedSlopes = 0, wrong = 0;
		double worst = 0;
		for(int trial = 0; trial < 5; trial++)
		{
			NN net = new NN(shape);
			net.Mutate(1f, 1f);
			float[] inputs = randomInputs();
			// The same network in doubles: weights[l][i][j], with the bias as the last j.
			double[][][] exact = net.layers.Select(layer => Enumerable.Range(0, layer.biases.Length)
				.Select(i => Enumerable.Range(0, layer.weights.GetLength(1)).Select(j => (double)layer.weights[i,j])
					.Concat(new[] { (double)layer.biases[i] }).ToArray()).ToArray()).ToArray();
			Func<double[]> run = () =>
			{
				double[] values = inputs.Select(v => (double)v).ToArray();
				for(int l = 0; l < exact.Length; l++)
				{
					double[] next = new double[exact[l].Length];
					for(int i = 0; i < next.Length; i++)
					{
						next[i] = exact[l][i][values.Length];
						for(int j = 0; j < values.Length; j++) next[i] += exact[l][i][j] * values[j];
						if(l < exact.Length - 1 && next[i] < 0) next[i] = 0;
					}
					values = next;
				}
				return values;
			};

			NN.PerWeight[] slopes = new NN.PerWeight[outputs];
			for(int k = 0; k < outputs; k++)
			{
				float[] one = new float[outputs];
				one[k] = 1f;
				slopes[k] = new NN.PerWeight(shape);
				net.Think(inputs);
				net.Backward(one, slopes[k]);
			}
			for(int l = 0; l < exact.Length; l++)
			{
				for(int i = 0; i < exact[l].Length; i++)
				{
					for(int j = 0; j < exact[l][i].Length; j++)
					{
						double was = exact[l][i][j];
						exact[l][i][j] = was + nudge;
						double[] up = run();
						exact[l][i][j] = was - nudge;
						double[] down = run();
						exact[l][i][j] = was;
						bool bias = j == exact[l][i].Length - 1;
						for(int k = 0; k < outputs; k++)
						{
							double measured = (up[k] - down[k]) / (2 * nudge);
							double given = bias ? slopes[k].biases[l][i] : slopes[k].weights[l][i,j];
							double off = Math.Abs(measured - given);
							worst = Math.Max(worst, off);
							checkedSlopes++;
							if(off > 0.001 * Math.Max(1, Math.Abs(measured))) wrong++;
						}
					}
				}
			}
		}
		Console.WriteLine("slopes: {0} checked against measured ones, {1} differ by more than 0.1% (the largest difference is {2})",
			checkedSlopes, wrong, worst.ToString("0.000000", inv));

		NN teacher = new NN(shape), student = new NN(shape);
		teacher.Mutate(1f, 0.5f);
		student.Mutate(1f, 0.5f);
		float[][] exam = Enumerable.Range(0, 500).Select(i => randomInputs()).ToArray();
		Func<float> examError = () => exam.Average(x =>
		{
			float[] want = (float[])teacher.Think(x).Clone(), got = student.Think(x);
			return want.Select((v, k) => 0.5f * (got[k] - v) * (got[k] - v)).Sum();
		});
		Console.WriteLine("learning: a network copies another one's outputs. Its error on 500 inputs it never trains on:");
		Console.WriteLine("  before any step   {0}", examError().ToString("0.0000", inv));
		for(int step = 1; step <= 40000; step++)
		{
			float[] x = randomInputs();
			student.Learn(x, (float[])teacher.Think(x).Clone(), 0.002f);
			if(step == 1000 || step == 10000 || step == 40000)
				Console.WriteLine("  after {0,6} steps {1}", step, examError().ToString("0.0000", inv));
		}
	}

	// Drives one brain alone on tracks numbered 1000-1019, which training never uses
	// unless you pick those seeds yourself.
	static void RunTest(string file)
	{
		if(!File.Exists(file))
		{
			Console.WriteLine("no brain file {0}: train one first (the sim saves {1}), or name a saved brain", file, BrainFile);
			return;
		}
		NN brain = LoadBrain(file);
		if(brain == null)
		{
			Console.WriteLine("{0} has more inputs or outputs than this version uses; train a new one", file);
			return;
		}
		int finished = 0;
		float total = 0;
		for(int seed = 1000; seed < 1020; seed++)
		{
			Track t = new Track(seed);
			Car c = new Car(brain, t);
			while(c.alive) c.Update(t, Evolution.Dt);
			if(c.finished) { finished++; total += c.finishTime; }
			Console.WriteLine("track {0}: {1}", seed, c.finished
				? "lap " + c.finishTime.ToString("0.00") + "s"
				: (c.crashed ? "crashed" : "stopped") + " at " + (100 * c.distance / t.route.length).ToString("0") + "%");
		}
		Console.WriteLine("finished {0}/20{1}", finished, finished > 0 ? ", average lap " + (total / finished).ToString("0.00") + "s" : "");
	}
}

public class SimForm : Form
{
	private Evolution evo;
	private bool fast;
	private string message = "";
	private readonly Timer timer = new Timer();
	private readonly Random trackSeeds = new Random();

	private static readonly Brush Grass = new SolidBrush(Color.FromArgb(46, 92, 52));
	private static readonly Brush Road = new SolidBrush(Color.FromArgb(70, 70, 76));
	private static readonly Pen Wall = new Pen(Color.FromArgb(220, 60, 60), 3);
	private static readonly Pen Ray = new Pen(Color.FromArgb(120, 255, 255, 120), 1);

	public SimForm(Track track)
	{
		Text = "Trackmania NN - evolving drivers";
		ClientSize = new Size(960, 780);
		DoubleBuffered = true;
		BackColor = Color.FromArgb(46, 92, 52);
		KeyPreview = true;

		evo = new Evolution(track);

		timer.Interval = 16;
		timer.Tick += (s, e) => Tick();
		timer.Start();
	}

	private void Tick()
	{
		if(fast)
		{
			// simulate as much as fits in ~14 ms, then draw once
			Stopwatch sw = Stopwatch.StartNew();
			while(sw.ElapsedMilliseconds < 14) evo.Step();
		}
		else
		{
			evo.Step();
		}
		Invalidate();
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		switch(e.KeyCode)
		{
			case Keys.Space:
				fast = !fast;
				break;
			case Keys.M:
				evo.mixTracks = !evo.mixTracks;
				message = evo.mixTracks ? "mix on: new track every generation" : "mix off";
				break;
			case Keys.N:
				evo.SetTrack(new Track(trackSeeds.Next()));
				message = "new track";
				break;
			case Keys.S:
				if(evo.bestBrainEver != null)
				{
					evo.bestBrainEver.Save(Program.BrainFile);
					message = "saved " + Program.BrainFile;
				}
				break;
			case Keys.L:
				if(File.Exists(Program.BrainFile))
				{
					NN loaded = Program.LoadBrain(Program.BrainFile);
					if(loaded == null)
					{
						message = Program.BrainFile + " has more inputs or outputs than this version uses";
					}
					else
					{
						evo.Reseed(loaded);
						message = "loaded " + Program.BrainFile;
					}
				}
				else
				{
					message = "no " + Program.BrainFile + " yet";
				}
				break;
			case Keys.R:
				evo = new Evolution(evo.track);
				message = "restarted";
				break;
		}
		base.OnKeyDown(e);
	}

	protected override void OnPaint(PaintEventArgs e)
	{
		Graphics g = e.Graphics;
		g.SmoothingMode = SmoothingMode.AntiAlias;
		Track t = evo.track;

		// fit the whole track in the window, below the text
		IEnumerable<PointF> all = t.outer.Concat(t.inner);
		float minX = all.Min(p => p.X), maxX = all.Max(p => p.X);
		float minY = all.Min(p => p.Y), maxY = all.Max(p => p.Y);
		const float top = 60, margin = 10;
		float scale = Math.Min((ClientSize.Width - 2 * margin) / (maxX - minX),
			(ClientSize.Height - top - margin) / (maxY - minY));
		GraphicsState view = g.Save();
		g.TranslateTransform(margin, top);
		g.ScaleTransform(scale, scale);
		g.TranslateTransform(-minX, -minY);

		using(Pen wall = new Pen(Color.FromArgb(220, 60, 60), 3 / scale))
		using(Pen line = new Pen(Color.White, 3 / scale))
		{
			if(t.closed)
			{
				g.FillPolygon(Road, t.outer);
				g.FillPolygon(Grass, t.inner);
				g.DrawPolygon(wall, t.outer);
				g.DrawPolygon(wall, t.inner);
			}
			else
			{
				g.FillPolygon(Road, t.outer.Concat(t.inner.Reverse()).ToArray());
				g.DrawLines(wall, t.outer);
				g.DrawLines(wall, t.inner);
				g.DrawLine(line, t.inner[t.inner.Length - 1], t.outer[t.outer.Length - 1]);
			}
			g.DrawLine(line, t.inner[0], t.outer[0]);
		}

		Car leader = evo.cars.Where(c => c.alive).OrderByDescending(c => c.distance).FirstOrDefault();

		foreach(Car c in evo.cars)
		{
			if(!c.alive || c == leader) continue;
			DrawCar(g, c, Color.FromArgb(160, 90, 170, 255));
		}

		if(leader != null)
		{
			// the points on the racing line the leader is looking at
			int seg = -1;
			float qx, qy;
			float s0 = t.route.Locate(leader.x, leader.y, ref seg, out qx, out qy);
			foreach(float ahead in Sensors.LookAhead)
			{
				float px, py;
				t.route.PointAt(s0 + ahead / Track.MetersPerPixel, out px, out py);
				g.DrawLine(Ray, leader.x, leader.y, px, py);
				float r = 3 / scale;
				g.FillEllipse(Brushes.Yellow, px - r, py - r, 2 * r, 2 * r);
			}
			DrawCar(g, leader, Color.Gold);
		}
		g.Restore(view);

		int alive = evo.cars.Count(c => c.alive);
		string lap = evo.bestLapEver < float.MaxValue ? evo.bestLapEver.ToString("0.00") + "s" : "-";
		string hud =
"Generation " + evo.generation + "   " + t.name + "   alive " + alive + "/" + evo.cars.Length +
			"   time " + evo.genTime.ToString("0.0") + "s   best lap " + lap +
			(fast ? "   [FAST]" : "") + (evo.mixTracks ? "   [MIX]" : "") + "\n" +
			"last: " + evo.lastSummary + "\n" +
			"Space fast  N new track  M mix  S save  L load  R restart   " + message;
		g.DrawString(hud, Font, Brushes.White, 8, 8);
	}

	private static void DrawCar(Graphics g, Car c, Color color)
	{
		GraphicsState state = g.Save();
		g.TranslateTransform(c.x, c.y);
		g.RotateTransform(c.heading * 180f / (float)Math.PI);
		using(SolidBrush b = new SolidBrush(color))
		{
			g.FillRectangle(b, -8, -4, 16, 8);
		}
		g.Restore(state);
	}
}
