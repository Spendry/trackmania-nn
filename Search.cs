using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// How much of the network's weight space evolution has tried.
//
// Every weight and bias is a 32-bit float, so each one can hold 2^32 bit patterns,
// and a network with P of them has (2^32)^P possible settings: 10^(P x 9.63).
// (A few bit patterns mean the same number, like +0 and -0, or are not numbers at
// all, but that barely moves an exponent this size.)
//
// "Tried" counts the different networks that have driven a run. Elites that are
// copied unchanged into the next generation are the same network, so they count once.
// The count is kept in tried.txt with the network shape, so it adds up across runs
// and starts over when the shape changes.
public class SearchStats
{
	public const string File = "tried.txt";

	private readonly int[] shape;
	private readonly HashSet<ulong> seen = new HashSet<ulong>();
	private long tried;

	public SearchStats(int[] shape)
	{
		this.shape = (int[])shape.Clone();
		if(!System.IO.File.Exists(File)) return;
		string[] lines = System.IO.File.ReadAllLines(File);
		string shapeLine = lines.FirstOrDefault(l => l.StartsWith("shape "));
		string countLine = lines.FirstOrDefault(l => l.StartsWith("tried "));
		if(shapeLine != null && countLine != null && shapeLine.Substring(6).Trim() == string.Join(" ", shape))
			long.TryParse(countLine.Substring(6).Trim(), out tried);
	}

	public long Tried { get { return tried; } }
	public int Parameters { get { return NN.ParameterCount(shape); } }

	// log10 of the number of possible networks of this shape.
	public double PossibleLog10 { get { return Parameters * 32 * Math.Log10(2); } }

	public void Add(NN brain)
	{
		if(seen.Add(brain.Fingerprint())) tried++;
	}

	public void Save()
	{
		System.IO.File.WriteAllLines(File, new[] { "shape " + string.Join(" ", shape), "tried " + tried });
	}

	// e.g. "searched: 1,240 networks tried of 10^13,891 possible (1 in 10^13,888)  [9-32-32-2: 1,442 weights and biases]"
	public string Summary()
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		double possible = PossibleLog10;
		double share = possible - Math.Log10(Math.Max(1, tried));
		return string.Format(inv, "searched: {0:N0} networks tried of 10^{1:N0} possible (1 in 10^{2:N0})  [{3}: {4:N0} weights and biases]",
			tried, Math.Floor(possible), Math.Floor(share), string.Join("-", shape), Parameters);
	}
}
