using System;
using System.Collections.Generic;

// Sized mutation. Plain mutation nudges every weight it picks by the same amount, but
// weights don't matter equally: a nudge to one barely changes the driving, and the
// same nudge to another turns the car into a wall. Backpropagation (NN.Backward) says
// which is which. Over the moments of a brain's last run, it gives how much each
// output moves with each weight; a weight's pull is the typical size of that. Each
// weight's nudge is then sized so that every nudge changes the driving about as much:
// smaller for a weight with more pull than most, bigger for one with less.
//
// The sizes are set so the children change as much in all as plain mutation's would:
// the same change, spread evenly over the weights instead of riding on a few.
//
// The judge (Judge.cs) can add where the driving should stay as it is: each moment
// then counts for as much as the judge says to keep it. A weight that only works in
// the moments where the run lost time has little pull left, so its nudges are bigger,
// and a weight that works where the run went well is nudged gently.
//
// Sizing mutations by output slopes is the idea of Lehman, Chen, Clune and Stanley,
// "Safe Mutations for Deep and Recurrent Neural Networks through Output Gradients"
// (2018). This is written from the paper's idea, not from its code.
public static class Sizing
{
	public const int Every = 4;          // goes by every 4th moment of the run (15 a second in the sim)
	public const float Smallest = 0.1f;  // a nudge is never sized below this
	public const float Largest = 4f;     // nor above this

	// The size of each weight's nudge for a brain, from the moments of its run: saw is
	// what it saw at each step. keep says how much each moment counts (null: all the
	// same). Null if there is nothing to go by.
	public static NN.PerWeight For(NN brain, IList<float[]> saw, float[] keep)
	{
		NN net = brain.Copy();   // Brain and Backward write to a network's nodes, so work on a copy
		int[] shape = net.shape;
		int outputs = shape[shape.Length - 1];
		NN.PerWeight pull = new NN.PerWeight(shape), slopes = new NN.PerWeight(shape);
		float[] one = new float[outputs];
		double counted = 0;
		for(int t = 0; t < saw.Count; t += Every)
		{
			float k = keep == null ? 1f : keep[t];
			if(saw[t] == null || k <= 0) continue;
			net.Think(saw[t]);
			for(int o = 0; o < outputs; o++)
			{
				one[o] = 1f;
				net.Backward(one, slopes);
				one[o] = 0f;
				for(int l = 0; l < pull.weights.Length; l++)
				{
					float[,] sum = pull.weights[l], s = slopes.weights[l];
					for(int i = 0; i < sum.GetLength(0); i++)
					{
						for(int j = 0; j < sum.GetLength(1); j++) sum[i,j] += k * s[i,j] * s[i,j];
						pull.biases[l][i] += k * slopes.biases[l][i] * slopes.biases[l][i];
					}
				}
			}
			counted += k;
		}
		if(counted <= 0) return null;

		// From sums of squares to pulls: the root of the mean square.
		List<float> pulls = new List<float>();
		Each(pull, v => { float p = (float)Math.Sqrt(v / counted); if(p > 0) pulls.Add(p); return p; });
		if(pulls.Count == 0) return null;

		// A weight's nudge is sized `level / pull`, within Smallest and Largest. The level
		// is the one where the children change as much in all as plain mutation's would:
		// where the sum of (size x pull) squared equals the sum of pull squared. That sum
		// only grows with the level, so halving the range finds it.
		double plain = 0, low = double.MaxValue, high = 0;
		foreach(float p in pulls)
		{
			plain += (double)p * p;
			low = Math.Min(low, p * Smallest);
			high = Math.Max(high, p * Largest);
		}
		for(int step = 0; step < 50; step++)
		{
			double level = Math.Sqrt(low * high), sum = 0;
			foreach(float p in pulls)
			{
				double size = Math.Max(Smallest, Math.Min(Largest, level / p));
				sum += size * p * size * p;
			}
			if(sum < plain) low = level; else high = level;
		}
		float found = (float)Math.Sqrt(low * high);

		// A weight with no pull at all (its node never fired, or its input was always 0)
		// has nothing to go by, so it keeps the plain size.
		Each(pull, p => p > 0 ? Math.Max(Smallest, Math.Min(Largest, found / p)) : 1f);
		return pull;
	}

	// Replaces every number in a PerWeight with change(number).
	static void Each(NN.PerWeight all, Func<float, float> change)
	{
		for(int l = 0; l < all.weights.Length; l++)
		{
			float[,] w = all.weights[l];
			for(int i = 0; i < w.GetLength(0); i++)
			{
				for(int j = 0; j < w.GetLength(1); j++) w[i,j] = change(w[i,j]);
				all.biases[l][i] = change(all.biases[l][i]);
			}
		}
	}
}
