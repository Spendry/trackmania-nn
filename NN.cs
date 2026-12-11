using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

// A small fully connected neural network that learns by evolution (copy + mutate).
//
// The idea comes from John Sorrentino's Neural-Network-Evolution-Sim-Tutorial: layers
// of weights and biases that turn what is sensed into what to do, changed by random
// nudges from one generation to the next. This file began as that tutorial's network,
// typed out by hand. The tutorial has no license, so the network was then written
// again in this project's own code, and none of the tutorial's code is here.
//
// It also has backpropagation (Backward): how much an output changes with every
// weight. Evolution uses that to size its mutations (see Sizing.cs), and Learn is
// one step of learning from it (see --backprop-test in Program.cs).
public class NN
{
	// One shared random source, so one seed repeats a whole run (see --seed).
	public static Random rng = new Random();

	// How many numbers go in, then how many nodes each layer has. The last layer's
	// nodes are the outputs.
	public int [] shape = {8,16,2};
	public Layer [] layers;   // one for each size after the first

	// The myth (see Myth.cs), in the game only: how much this brain trusts each part of
	// it, and the section times of its last run and of its parent's, which it learns
	// from. Null until the game sets them. Copies carry them, and trust is saved.
	public float[] trust, parentSplits, runSplits;

	// A row of nodes. Each node has one weight for every number the layer reads, and a bias.
	public class Layer
	{
		public float[,] weights;   // [node, input]
		public float[] biases;     // [node]
		public float[] inputs;     // what the last Pass read; Backward needs it
		public float[] outputs;    // what the last Pass gave

		public Layer(int inputCount, int nodeCount)
		{
			weights = new float [nodeCount, inputCount];
			biases = new float [nodeCount];
			outputs = new float [nodeCount];
		}

		// What the layer gives for these inputs. A node adds up each input times the
		// node's weight for it, then adds its bias. With relu, a node that comes out
		// below 0 gives 0 instead (ReLU).
		public float[] Pass(float[] read, bool relu)
		{
			int inputCount = weights.GetLength(1);
			inputs = read;
			outputs = new float [biases.Length];

			for(int node = 0; node < outputs.Length; node++)
			{
				float sum = 0;
				for(int j = 0; j < inputCount; j++)
				{
					sum += weights[node,j] * read[j];
				}
				sum += biases[node];
				outputs[node] = relu && sum < 0 ? 0 : sum;
			}

			return outputs;
		}

		// Backpropagation through this layer, after a Pass. slopes says how much the
		// number being measured changes with each node of this layer. This works out the
		// same for each weight and bias, and returns it for each of the layer's inputs:
		// the slopes to hand to the layer before.
		//
		// A node is the sum of weights times inputs, plus its bias. So a weight's slope is
		// its node's slope times the input it multiplies, a bias's slope is its node's
		// slope, and an input's slope is the sum, over the nodes, of each node's slope
		// times the weight that input goes through.
		//
		// relu says the layer's Pass had it. A node that came out as 0 doesn't move when
		// its weights do, so it passes nothing back.
		public float[] Backward(float[] slopes, bool relu, float[,] weightSlopes, float[] biasSlopes)
		{
			int inputCount = weights.GetLength(1);
			float[] inputSlopes = new float [inputCount];

			for(int i = 0; i < biases.Length; i++)
			{
				float slope = slopes[i];
				if(relu && outputs[i] <= 0)
				{
					slope = 0;
				}

				biasSlopes[i] = slope;
				for(int j = 0; j < inputCount; j++)
				{
					weightSlopes[i,j] = slope * inputs[j];
					inputSlopes[j] += weights[i,j] * slope;
				}
			}

			return inputSlopes;
		}

		public Layer Copy()
		{
			Layer copy = new Layer(weights.GetLength(1), biases.Length);
			Array.Copy(weights, copy.weights, weights.Length);
			Array.Copy(biases, copy.biases, biases.Length);
			return copy;
		}
	}

	// A network of this shape. All weights start at 0; call Mutate to give them values.
	public NN(int [] shape)
	{
		if(shape.Length < 3)
		{
			throw new ArgumentException("a network's shape needs an input size, at least one hidden layer and an output size");
		}

		this.shape = (int[])shape.Clone();
		layers = new Layer[shape.Length - 1];
		for(int l = 0; l < layers.Length; l++)
		{
			layers[l] = new Layer(shape[l], shape[l + 1]);
		}
	}

	// What the network gives for these inputs: each layer reads what the one before it
	// gave. Every layer but the last has the ReLU. The last has none, so the outputs
	// can be negative.
	public float[] Think(float [] inputs)
	{
		float[] signal = inputs;
		for(int l = 0; l < layers.Length; l++)
		{
			signal = layers[l].Pass(signal, l < layers.Length - 1);
		}
		return signal;
	}

	// Evolution's change to a copy: each weight and bias has `chance` of being nudged
	// by a random amount between -amount and +amount.
	public void Mutate(float chance, float amount)
	{
		Mutate(chance, amount, null);
	}

	// The same, with each nudge multiplied by that weight's or bias's own size (see
	// Sizing.cs). With no sizes, every nudge is the same size.
	public void Mutate(float chance, float amount, PerWeight sizes)
	{
		for(int l = 0; l < layers.Length; l++)
		{
			float[,] w = layers[l].weights;
			float[] b = layers[l].biases;
			int inputCount = w.GetLength(1);

			// Node by node: its weights, then its bias. A seed repeats a run only while
			// the random numbers are drawn in this order.
			for(int node = 0; node < b.Length; node++)
			{
				for(int j = 0; j < inputCount; j++)
				{
					if(rng.NextDouble() < chance)
					{
						w[node,j] += RandomRange(-1f, 1f) * amount * (sizes == null ? 1f : sizes.weights[l][node,j]);
					}
				}

				if(rng.NextDouble() < chance)
				{
					b[node] += RandomRange(-1f, 1f) * amount * (sizes == null ? 1f : sizes.biases[l][node]);
				}
			}
		}
	}

	// One number for every weight and bias of a network: an array per layer, the same
	// shapes as the layers' own. Backward fills one with slopes.
	public class PerWeight
	{
		public float[][,] weights;
		public float[][] biases;

		public PerWeight(int [] shape)
		{
			weights = new float [shape.Length - 1][,];
			biases = new float [shape.Length - 1][];
			for(int i = 0; i < shape.Length - 1; i++)
			{
				weights[i] = new float [shape[i + 1], shape[i]];
				biases[i] = new float [shape[i + 1]];
			}
		}
	}

	// Backpropagation: how much one number changes with every weight and bias. Call
	// Think(inputs) first, since this reads what each layer saw and gave. outputSlopes
	// says how much the number changes with each output: to measure output 1 itself,
	// that is 0 1 0; to measure an error, it is the error's slope at each output. The
	// slopes are worked back from the last layer to the first, each layer handing the
	// one before it the slopes of its inputs (the chain rule), and go into `into`.
	public void Backward(float [] outputSlopes, PerWeight into)
	{
		float [] slopes = outputSlopes;
		for(int i = layers.Length - 1; i >= 0; i--)
		{
			// every layer but the last has the ReLU (see Think)
			bool relu = i < layers.Length - 1;
			slopes = layers[i].Backward(slopes, relu, into.weights[i], into.biases[i]);
		}
	}

	// One step of learning by backpropagation. The error is half the sum, over the
	// outputs, of (output - target) squared, so its slope at each output is
	// output - target. Every weight and bias then moves against its slope, by rate
	// times the slope, which makes the error for these inputs a little smaller.
	// Returns the error before the step.
	public float Learn(float [] inputs, float [] target, float rate)
	{
		PerWeight slopes;
		float error = ErrorSlopes(inputs, target, out slopes);
		Step(slopes, rate);
		return error;
	}

	// The same step, sized by how far it moves the outputs: about `part` of the way to
	// the target (0.1 is a tenth of the way). A fixed rate moves the outputs further the
	// bigger the numbers inside the network are, and can overshoot; this can't.
	//
	// A step of `rate` lowers the error by about rate times the sum of every slope
	// squared. Going `part` of the way to the target lowers the error by about
	// 2 x part x error. So the rate that does it is 2 x part x error over that sum.
	public float LearnPart(float [] inputs, float [] target, float part)
	{
		PerWeight slopes;
		float error = ErrorSlopes(inputs, target, out slopes);

		float steep = 0;
		for(int l = 0; l < layers.Length; l++)
		{
			foreach(float s in slopes.weights[l]) steep += s * s;
			foreach(float s in slopes.biases[l]) steep += s * s;
		}

		if(steep > 0)
		{
			Step(slopes, 2 * part * error / steep);
		}
		return error;
	}

	// The error for these inputs against the target, and its slope for every weight and bias.
	private float ErrorSlopes(float [] inputs, float [] target, out PerWeight slopes)
	{
		float [] outputs = Think(inputs);
		float [] outputSlopes = new float [outputs.Length];
		float error = 0;
		for(int k = 0; k < outputs.Length; k++)
		{
			outputSlopes[k] = outputs[k] - target[k];
			error += 0.5f * outputSlopes[k] * outputSlopes[k];
		}

		slopes = new PerWeight(shape);
		Backward(outputSlopes, slopes);
		return error;
	}

	// Moves every weight and bias against its slope, by rate times the slope.
	private void Step(PerWeight slopes, float rate)
	{
		for(int l = 0; l < layers.Length; l++)
		{
			float [,] w = layers[l].weights;
			for(int i = 0; i < w.GetLength(0); i++)
			{
				for(int j = 0; j < w.GetLength(1); j++)
				{
					w[i,j] -= rate * slopes.weights[l][i,j];
				}
				layers[l].biases[i] -= rate * slopes.biases[l][i];
			}
		}
	}

	// A deep copy, so mutating the child never changes the parent.
	public NN Copy()
	{
		NN copy = new NN(shape);
		for(int i = 0; i < layers.Length; i++)
		{
			copy.layers[i] = layers[i].Copy();
		}
		CopyMyth(copy);
		return copy;
	}

	// What a copy inherits of the myth: the trust, and as its parent's section times,
	// the run this brain just drove (or, if it hasn't driven, its own parent's).
	void CopyMyth(NN copy)
	{
		copy.trust = trust == null ? null : (float[])trust.Clone();
		copy.parentSplits = runSplits ?? parentSplits;
	}

	// A copy that takes more inputs. The new inputs are added at the end with zero
	// weights, so the copy drives exactly like the original until evolution gives them
	// weight. Used when the program gains inputs, so saved brains keep working.
	public NN WidenInputs(int newInputCount)
	{
		if(newInputCount < shape[0]) throw new ArgumentException("can only add inputs, not remove them");
		int[] wider = (int[])shape.Clone();
		wider[0] = newInputCount;
		NN wide = new NN(wider);
		for(int l = 1; l < layers.Length; l++) wide.layers[l] = layers[l].Copy();
		Layer first = layers[0], target = wide.layers[0];
		for(int i = 0; i < first.weights.GetLength(0); i++)
			for(int j = 0; j < first.weights.GetLength(1); j++)
				target.weights[i,j] = first.weights[i,j];
		Array.Copy(first.biases, target.biases, first.biases.Length);
		CopyMyth(wide);
		return wide;
	}

	// A copy with more outputs. The new outputs are added at the end with zero weights
	// and the given bias, so they hold that value until evolution gives them weight.
	// Used when the program gains outputs (Controls), so saved brains keep working.
	public NN WidenOutputs(int newOutputCount, float bias)
	{
		int last = shape.Length - 1;
		if(newOutputCount < shape[last]) throw new ArgumentException("can only add outputs, not remove them");
		int[] wider = (int[])shape.Clone();
		wider[last] = newOutputCount;
		NN wide = new NN(wider);
		for(int l = 0; l < layers.Length - 1; l++) wide.layers[l] = layers[l].Copy();
		Layer old = layers[layers.Length - 1], target = wide.layers[layers.Length - 1];
		for(int i = 0; i < newOutputCount; i++)
		{
			bool had = i < old.biases.Length;
			for(int j = 0; j < old.weights.GetLength(1); j++)
				target.weights[i,j] = had ? old.weights[i,j] : 0f;
			target.biases[i] = had ? old.biases[i] : bias;
		}
		CopyMyth(wide);
		return wide;
	}

	// Sets one output's weights to zero and its bias to the given value, so it holds
	// that value until mutation gives it weight.
	public void ClearOutput(int output, float bias)
	{
		Layer outLayer = layers[layers.Length - 1];
		for(int j = 0; j < outLayer.weights.GetLength(1); j++) outLayer.weights[output,j] = 0f;
		outLayer.biases[output] = bias;
	}

	// Sets the first layer's weights from input `first` on to zero, so those inputs
	// have no effect until mutation gives them some.
	public void ClearInputWeights(int first)
	{
		float[,] w = layers[0].weights;
		for(int i = 0; i < w.GetLength(0); i++)
			for(int j = first; j < w.GetLength(1); j++)
				w[i,j] = 0;
	}

	// How many weights and biases a network of this shape has.
	public static int ParameterCount(int[] shape)
	{
		int n = 0;
		for(int i = 0; i < shape.Length - 1; i++) n += shape[i] * shape[i + 1] + shape[i + 1];
		return n;
	}

	// A 64-bit fingerprint of every weight and bias, so two identical networks give the
	// same number and different ones (almost surely) don't. FNV-1a over the float bits.
	public ulong Fingerprint()
	{
		ulong h = 14695981039346656037UL;
		foreach(int v in shape) h = (h ^ (uint)v) * 1099511628211UL;
		foreach(Layer layer in layers)
		{
			foreach(float w in layer.weights) h = (h ^ (uint)BitConverter.SingleToInt32Bits(w)) * 1099511628211UL;
			foreach(float b in layer.biases) h = (h ^ (uint)BitConverter.SingleToInt32Bits(b)) * 1099511628211UL;
		}
		return h;
	}

	public static float RandomRange(float min, float max)
	{
		return min + (float)rng.NextDouble() * (max - min);
	}

	// Text format: first line is the shape, then for each layer one line of weights
	// per node followed by one line of biases. Then, if it has one, a "trust" line with
	// its trust in each part of the myth.
	public void Save(string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		StringBuilder sb = new StringBuilder();
		sb.AppendLine(string.Join(" ", shape));
		foreach(Layer layer in layers)
		{
			int nodes = layer.weights.GetLength(0);
			int inputs = layer.weights.GetLength(1);
			for(int i = 0; i < nodes; i++)
			{
				float[] row = new float[inputs];
				for(int j = 0; j < inputs; j++) row[j] = layer.weights[i,j];
				sb.AppendLine(string.Join(" ", row.Select(v => v.ToString("R", inv))));
			}
			sb.AppendLine(string.Join(" ", layer.biases.Select(v => v.ToString("R", inv))));
		}
		if(trust != null) sb.AppendLine("trust " + string.Join(" ", trust.Select(v => v.ToString("R", inv))));   // whole, as it drove with
		File.WriteAllText(path, sb.ToString());
	}

	public static NN Load(string path)
	{
		string[] lines = File.ReadAllLines(path).Where(l => l.Trim().Length > 0).ToArray();
		int line = 0;
		int[] shape = Numbers(lines[line++]).Select(v => (int)v).ToArray();
		NN nn = new NN(shape);
		foreach(Layer layer in nn.layers)
		{
			int nodes = layer.weights.GetLength(0);
			for(int i = 0; i < nodes; i++)
			{
				float[] row = Numbers(lines[line++]);
				for(int j = 0; j < row.Length; j++) layer.weights[i,j] = row[j];
			}
			float[] biases = Numbers(lines[line++]);
			Array.Copy(biases, layer.biases, biases.Length);
		}
		if(line < lines.Length && lines[line].StartsWith("trust "))
			nn.trust = Numbers(lines[line].Substring(6));
		return nn;
	}

	private static float[] Numbers(string line)
	{
		return line.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries)
			.Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
	}
}
