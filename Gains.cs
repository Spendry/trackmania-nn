using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// The gains net: a network that doesn't drive. It watches every run of every driver
// and learns, by backpropagation, what makes a car gain speed: given what a driver saw
// at some moment and what it did then (steering, gas, brake), how much faster the car
// went along the line over the next two seconds than it was going at that moment.
// That is its map of causes. A crash or a stall shows up as speed lost, since the car
// covers no more line after it.
//
// What a driver sees is the same on every track (the line ahead, its speed, the rays:
// see Sensors), so one gains net serves them all. It is kept in one file, gains.brain,
// beside the tracks folder: every run on every map adds to it, and every map's
// training reads it.
//
// It is used to teach. For each moment of a good driver's run, it is asked whether
// some other action there (steering a little more to either side, the gas or the
// brake the other way) would have gained more than what the driver did. Where it
// says so by a clear margin, that is a lesson. A few children of each generation are
// taught instead of mutated: copies of a good driver that take some of its lessons,
// each one a step of backpropagation toward the action the gains net prefers
// (NN.LearnPart). Evolution then judges them like any other child, by how they
// drive, so a wrong lesson costs one car a run and nothing more.
public class Gains
{
	public const string FileName = "gains.brain";
	public const int Actions = 3;             // steering, gas and brake, ahead of what the driver saw
	public const float AheadSeconds = 2f;     // the gain is counted over the next 2 s
	public const float GainScale = 25f;       // m/s gained that counts as 1.0
	public const int Every = 4;               // it studies every 4th moment of a run
	public const float StudyPart = 0.05f;     // how far one moment moves its answer (see NN.LearnPart)
	public const float SteerStep = 0.3f;      // the other steering it considers: this much to either side
	public const float Margin = 0.1f;         // a lesson needs this much more gain expected: 2.5 m/s
	// Lessons kept per run (the ones expected to gain the most), and how far a taught child
	// goes toward each: picked per child between these. Few and gentle: with 64 lessons
	// taken a tenth to half of the way, every taught child drove worse than every mutated one.
	public static int MostLessons = 8;
	public static float TeachLeast = 0.02f, TeachMost = 0.1f;
	// If above 0, a taught child is also mutated after its lessons, like any other child:
	// this share of its weights, by up to this amount.
	public static float AlsoMutateChance = 0f, AlsoMutateAmount = 0f;

	public static readonly int[] Shape = { Actions + Sensors.InputCount, 32, 32, 1 };

	public readonly NN net;
	public long studied;   // moments learned from since this was made or loaded

	public Gains()
	{
		net = new NN(Shape);
		net.Mutate(1f, 0.3f);
	}

	private Gains(NN net) { this.net = net; }

	// The gains net in this file, or a new one if there is none or it was made for
	// another number of inputs.
	public static Gains LoadOrNew(string path)
	{
		if(File.Exists(path))
		{
			NN net = NN.Load(path);
			if(net.shape.SequenceEqual(Shape)) return new Gains(net);
			Console.WriteLine("{0} was made for {1} inputs, not {2}; starting a new one",
				path, net.shape[0], Shape[0]);
		}
		return new Gains();
	}

	public void Save(string path) { net.Save(path); }

	// One moment that could have gone better: what the driver saw, and the action the
	// gains net expects more from.
	public class Lesson
	{
		public float[] saw;
		public float steer;
		public bool gas, brake;
		public float more;   // how much more gain it expects, in units of GainScale
	}

	// The gain it expects from an action at a moment, in units of GainScale.
	public float Expect(float[] saw, float steer, bool gas, bool brake)
	{
		return net.Think(Join(saw, steer, gas, brake))[0];
	}

	static float[] Join(float[] saw, float steer, bool gas, bool brake)
	{
		float[] x = new float[Actions + saw.Length];
		x[0] = steer;
		x[1] = gas ? 1f : 0f;
		x[2] = brake ? 1f : 0f;
		Array.Copy(saw, 0, x, Actions, saw.Length);
		return x;
	}

	// The speed gained after each step of a run, in m/s: the car's average speed along
	// the line over the next AheadSeconds, less its speed at that step. A run that
	// ended short of the finish covers no more line after its last step. NaN for the
	// steps of a finished run too close to the finish to tell.
	public static float[] Gained(DriveMemory run, bool finished, float metersPerUnit)
	{
		IList<float> times = run.Times;
		int n = times.Count, later = 0;
		float[] gained = new float[n];
		for(int t = 0; t < n; t++)
		{
			float until = times[t] + AheadSeconds;
			while(later < n - 1 && times[later] < until) later++;
			float over = times[later] - times[t];
			if(times[later] < until)
			{
				if(finished) { gained[t] = float.NaN; continue; }
				over = AheadSeconds;
			}
			gained[t] = (run.along[later] - run.along[t]) * metersPerUnit / over - run.speeds[t];
		}
		return gained;
	}

	// Learns from one run: for every few moments, what the driver saw and did, and the
	// speed that followed.
	public void Study(DriveMemory run, bool finished, float metersPerUnit)
	{
		float[] gained = Gained(run, finished, metersPerUnit);
		for(int t = NN.rng.Next(Every); t < gained.Length; t += Every)
		{
			if(float.IsNaN(gained[t]) || run.saw[t] == null || run.answered[t] == null) continue;
			Controls did = Controls.FromOutputs(run.answered[t]);
			float target = Math.Max(-2f, Math.Min(2f, gained[t] / GainScale));
			net.LearnPart(Join(run.saw[t], did.Steer, did.Gas, did.Brake), new[] { target }, StudyPart);
			studied++;
		}
	}

	// The lessons in a run: the moments where another action is expected to gain more
	// than the one taken, by Margin or more. At most MostLessons, the biggest first.
	public List<Lesson> Lessons(DriveMemory run)
	{
		List<Lesson> lessons = new List<Lesson>();
		for(int t = 0; t < run.saw.Count; t += Every)
		{
			if(run.saw[t] == null || run.answered[t] == null) continue;
			Controls did = Controls.FromOutputs(run.answered[t]);
			float now = Expect(run.saw[t], did.Steer, did.Gas, did.Brake);
			Lesson best = null;
			for(int turn = -1; turn <= 1; turn++)
			{
				float steer = Math.Max(-1f, Math.Min(1f, did.Steer + turn * SteerStep));
				for(int pedals = 0; pedals < 4; pedals++)
				{
					bool gas = (pedals & 1) != 0, brake = (pedals & 2) != 0;
					if(steer == did.Steer && gas == did.Gas && brake == did.Brake) continue;
					float more = Expect(run.saw[t], steer, gas, brake) - now;
					if(more >= Margin && (best == null || more > best.more))
						best = new Lesson { saw = run.saw[t], steer = steer, gas = gas, brake = brake, more = more };
				}
			}
			if(best != null) lessons.Add(best);
		}
		return lessons.OrderByDescending(l => l.more).Take(MostLessons).ToList();
	}

	// Teaches some of a generation's children: `count` of them, from next[first] on, are
	// replaced by taught ones. A taught child is a copy of one of the elites (the better
	// ones more often, as in Evolution.Breed) that takes about half of the lessons in that
	// elite's run (runs[e] is the run elites[e] just drove), picked at random, and goes
	// between TeachLeast and TeachMost of the way to each. So no two taught children are
	// the same. Where an elite's run has no lessons, the child that was there stays.
	// Returns which children were taught.
	public bool[] TeachChildren(NN[] next, NN[] elites, IList<DriveMemory> runs, int first, int count)
	{
		bool[] taught = new bool[next.Length];
		List<Lesson>[] lessons = new List<Lesson>[elites.Length];
		for(int i = Math.Max(first, elites.Length); i < Math.Min(next.Length, first + count); i++)
		{
			int pick = (int)(Math.Pow(NN.rng.NextDouble(), 2) * elites.Length);
			if(lessons[pick] == null) lessons[pick] = Lessons(runs[pick]);
			List<Lesson> some = lessons[pick].Where(l => NN.rng.NextDouble() < 0.5).ToList();
			if(some.Count == 0) continue;
			NN child = elites[pick].Copy();
			Teach(child, some, NN.RandomRange(TeachLeast, TeachMost));
			if(AlsoMutateChance > 0) child.Mutate(AlsoMutateChance, AlsoMutateAmount);
			next[i] = child;
			taught[i] = true;
		}
		return taught;
	}

	// Teaches a driver its lessons: for each, one step of backpropagation that moves
	// its outputs `part` of the way toward the lesson's action. Only the outputs that
	// have to change are asked to: one that already gives the action is left where it is.
	public static void Teach(NN driver, IList<Lesson> lessons, float part)
	{
		foreach(Lesson lesson in lessons)
		{
			float[] target = (float[])driver.Think(lesson.saw).Clone();
			Controls does = Controls.FromOutputs(target);
			bool changed = false;
			if(Math.Abs(does.Steer - lesson.steer) > 0.01f) { target[1] = lesson.steer; changed = true; }
			// output 0: gas above 0, and it also brakes below -0.5 (see Controls)
			if(lesson.gas && !does.Gas) { target[0] = 0.5f; changed = true; }
			if(!lesson.gas && does.Gas) { target[0] = -0.25f; changed = true; }
			if(lesson.brake && !does.Brake) { target[Controls.BrakeOutput] = 0.5f; changed = true; }
			if(!lesson.brake && does.Brake)
			{
				if(target[Controls.BrakeOutput] > 0f) target[Controls.BrakeOutput] = Controls.BrakeOff;
				if(target[0] < -0.5f) target[0] = -0.25f;
				changed = true;
			}
			if(changed) driver.LearnPart(lesson.saw, target, part);
		}
	}
}
