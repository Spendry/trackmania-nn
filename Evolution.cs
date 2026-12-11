using System;
using System.Globalization;
using System.Linq;

// Runs one generation of cars at a time (they drive through each other, like ghosts),
// then keeps the best few brains and fills the rest with mutated copies of them.
public class Evolution
{
	public const float Dt = 1f / 60f;
	public const float ProfileBin = 2f / Track.MetersPerPixel;   // 2 m, in pixels

	public int populationSize = 50;
	public int eliteCount = 5;
	public float mutationChance = 0.05f;   // per weight; about 104 of the 2,083 change per child
	public float mutationAmount = 0.3f;
	// The size of every new brain, in the sim and the game: inputs, hidden layers, outputs.
	// 28 inputs, two hidden layers of 32 nodes, 3 outputs: 2,083 weights and biases.
	public static readonly int[] BrainShape = { Sensors.InputCount, 32, 32, Controls.OutputCount };

	public int[] shape = BrainShape;

	// How children are mutated. Plain nudges every weight it picks by the same amount.
	// Sized, the default, sizes each nudge by how much that weight moves the driving
	// (see Sizing.cs). Judged is sized mutation with the judge as well, which says where
	// the driving may change most (see Judge.cs).
	public enum Mutation { Plain, Sized, Judged }
	public Mutation mutation = Mutation.Sized;

	// The gains net (see Gains.cs), if this training has one: it studies every run, and
	// teaches this many children of each generation in place of mutating them.
	public Gains gains;
	public int taught;
	private bool[] wasTaught;   // which of this generation's cars are taught children

	// The share of each second lost to speed given up for nothing that is taken off a
	// car's score (see Punish). 0, the sim's default, is off: --punish turns it on.
	public float punish;

	public bool mixTracks;   // a new random track every generation, so brains learn to drive any track
	public Track track;
	public Car[] cars;
	public int generation = 1;
	public float genTime;
	public float bestFitnessEver;
	public float bestLapEver = float.MaxValue;
	public NN bestBrainEver;
	public SpeedProfile bestProfile;   // the best run's speed along the line, an input for every car
	public Pace bestPace;              // the best run's times along the line, which the judge compares runs with
	public Pace record;                // if set, the judge compares with this instead (the sim has no world record of its own)
	public string lastSummary = "";

	public Evolution(Track track)
	{
		this.track = track;
		NN[] brains = new NN[populationSize];
		for(int i = 0; i < populationSize; i++)
		{
			brains[i] = new NN(shape);
			brains[i].Mutate(1f, 1f);   // every weight gets a random start
			Controls.StartUnused(brains[i]);   // the newer inputs and the brake output start unused
		}
		Spawn(brains);
	}

	private void Spawn(NN[] brains)
	{
		cars = brains.Select(b => new Car(b, track) { reference = bestProfile, punishShare = punish }).ToArray();
		genTime = 0;
	}

	// Advances every car by one tick. Returns true when a new generation started.
	public bool Step()
	{
		bool anyAlive = false;
		foreach(Car c in cars)
		{
			if(!c.alive) continue;
			c.Update(track, Dt);
			anyAlive |= c.alive;
		}
		genTime += Dt;

		if(!anyAlive)
		{
			NextGeneration();
			return true;
		}
		return false;
	}

	public void NextGeneration()
	{
		Car[] ranked = cars.OrderByDescending(c => c.Fitness).ToArray();
		if(punish > 0)
		{
			// the generation's best is the best run without punishments, as in the game
			Car plainBest = ranked.OrderByDescending(c => c.Plain).First();
			ranked = new[] { plainBest }.Concat(ranked.Where(c => c != plainBest)).ToArray();
		}
		Car best = ranked[0];
		// With mixed tracks, scores from different tracks can't be compared, so the
		// newest generation's winner is kept: it has to keep winning on new tracks.
		if(mixTracks || best.Plain > bestFitnessEver || bestBrainEver == null)
		{
			bestFitnessEver = best.Plain;
			bestBrainEver = best.brain.Copy();
			// Every track is different with mixed tracks, so there is no best run to compare with.
			bestProfile = mixTracks ? null : SpeedProfile.FromRun(best.memory, ProfileBin);
			if(bestProfile != null) bestProfile.lapTime = best.finished ? best.finishTime : 0;
			bestPace = mixTracks ? null : Pace.FromRun(best.memory.Times, best.memory.along, ProfileBin);
		}
		if(best.finished) bestLapEver = Math.Min(bestLapEver, best.finishTime);

		CultureInfo inv = CultureInfo.InvariantCulture;
		int finishers = cars.Count(c => c.finished);
		if(gains != null) foreach(Car c in cars) gains.Study(c.memory, c.finished, Track.MetersPerPixel);
		lastSummary = string.Format(inv, "gen {0,4}  progress {1,4:0}%  finished {2,2}/{3}  {4}",
			generation,
			100 * Math.Min(1, best.distance / track.route.length),
			finishers, cars.Length,
			best.finished ? "best lap " + best.finishTime.ToString("0.00", inv) + "s" : "");
		if(punish > 0) lastSummary += string.Format(inv, "  punished {0}", cars.Count(c => c.Punished > 0));
		if(wasTaught != null)
			lastSummary += string.Format(inv, "  taught {0}, {1} of them in the top {2}", wasTaught.Count(w => w),
				ranked.Take(eliteCount).Count(c => wasTaught[Array.IndexOf(cars, c)]), eliteCount);

		Car[] top = ranked.Take(eliteCount).ToArray();
		NN[] elites = top.Select(c => c.brain).ToArray();
		NN.PerWeight[] sizes = mutation == Mutation.Plain ? null : top.Select(c => SizesFor(c)).ToArray();
		generation++;
		if(mixTracks) track = new Track(NN.rng.Next());
		NN[] next = Breed(elites, populationSize, mutationChance, mutationAmount, 0, 0, 0, 0, sizes);
		wasTaught = gains != null && taught > 0
			? gains.TeachChildren(next, elites, top.Select(c => c.memory).ToArray(), populationSize - taught, taught) : null;
		Spawn(next);
	}

	// The size of each weight's nudge for the children of this car's brain, from the run
	// it just drove (see Sizing.cs), with the judge's marks if the mutation is judged.
	private NN.PerWeight SizesFor(Car c)
	{
		float[] keep = null;
		if(mutation == Mutation.Judged)
			keep = Judge.Keep(Judge.Lost(c.memory, c.finished, record ?? bestPace, Judge.AheadMeters / Track.MetersPerPixel, ProfileBin));
		return Sizing.For(c.brain, c.memory.saw, keep);
	}

	private NN[] Breed(NN[] elites)
	{
		return Breed(elites, populationSize, mutationChance, mutationAmount);
	}

	// Elites go through unchanged, so the best brain is never lost.
	// Better-ranked elites are picked as parents more often.
	// The game trainer uses this too.
	public static NN[] Breed(NN[] elites, int size, float mutationChance, float mutationAmount)
	{
		return Breed(elites, size, mutationChance, mutationAmount, 0, 0, 0, 0);
	}

	// The same, but the last bigJumps children are mutated harder: bigChance of their
	// weights each change by up to an amount picked per child between bigMin and bigMax.
	// Small steps fine-tune the best brain; big jumps try things far enough from it
	// to find a different way through a corner. The game trainer uses this.
	public static NN[] Breed(NN[] elites, int size, float mutationChance, float mutationAmount,
		int bigJumps, float bigChance, float bigMin, float bigMax)
	{
		return Breed(elites, size, mutationChance, mutationAmount, bigJumps, bigChance, bigMin, bigMax, null);
	}

	// The same, with sized mutation: sizes[e] is the size of each weight's nudge for the
	// children of elites[e] (see Sizing.cs), or null for plain nudges. Big jumps stay plain.
	public static NN[] Breed(NN[] elites, int size, float mutationChance, float mutationAmount,
		int bigJumps, float bigChance, float bigMin, float bigMax, NN.PerWeight[] sizes)
	{
		NN[] next = new NN[size];
		bigJumps = Math.Max(0, Math.Min(bigJumps, size - elites.Length));
		for(int i = 0; i < size; i++)
		{
			if(i < elites.Length)
			{
				next[i] = elites[i].Copy();
				continue;
			}
			int pick = (int)(Math.Pow(NN.rng.NextDouble(), 2) * elites.Length);
			NN child = elites[pick].Copy();
			if(i >= size - bigJumps)
				child.Mutate(bigChance, NN.RandomRange(bigMin, bigMax));
			else
				child.Mutate(mutationChance, mutationAmount, sizes == null ? null : sizes[pick]);
			next[i] = child;
		}
		return next;
	}

	// Start a whole population from one saved brain.
	public void Reseed(NN brain)
	{
		Spawn(Breed(new[] { brain }));
	}

	// Same brains, new track: restarts the current generation.
	public void SetTrack(Track t)
	{
		track = t;
		bestProfile = null;
		bestPace = null;
		Spawn(cars.Select(c => c.brain).ToArray());
	}
}
