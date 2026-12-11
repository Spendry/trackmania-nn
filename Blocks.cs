using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

// The map's blocks: what the track is made of, read from the map's own file.
//
// A TrackMania Nations Forever map is a grid of blocks, 32 m by 32 m across and 8 m
// high: straights, curves, slopes, platforms, the start, the checkpoints and the
// finish. The map's .Challenge.Gbx lists every block by name, with the grid cell of
// its lowest corner and which way it faces. A replay carries a whole copy of its map,
// so the world record's replay gives the blocks too, with no map file needed.
//
// The file only gives that one corner, so each block's size, in cells, comes from the
// table below. They were measured against the world records of A01-Race, A02-Race,
// A03-Race and D02-Race (and a second run on D02): with them, every part of each run is
// over a block at the car's height apart from jumps, a grass cut and a wall ride. Runs
// on four harder maps (C03-Acrobatic, C08-Obstacle, D12-Speed and D13-Race) added the
// climbing diagonals, loops and dirt roads: on those, every part is over a block apart
// from jumps, the open tops of two loops, and a fall off D12-Speed's half-pipe. A
// block that isn't in the table is taken as one cell and listed when the blocks are
// read, so its size can be added; Check says how much of a run the blocks explain.
//
// The blocks are kept in the track's folder as blocks.txt, one block a line:
// "x y z direction name flags" (the cell of its lowest corner, 0 to 3 for which way it
// faces, and the map's flags for the block, which say which variant of it this is).
public class TrackBlocks
{
	public const string FileName = "blocks.txt";
	public const float CellSize = 32f;     // meters across a grid cell
	public const float LevelHeight = 8f;   // meters per level up

	public class Block
	{
		public string name = "";   // without the environment's name in front: RoadMainGTCurve2
		public int dir, x, y, z;   // which way it faces (0 to 3), and the cell of its lowest corner
		public uint flags;         // the map's flags for it; the lowest 6 bits are its variant
		public int Variant { get { return (int)(flags & 0x3F); } }
	}

	public enum Kind { None, Road, Banked, Dirt, Platform, TubeRoad }

	public string map = "";
	public readonly List<Block> blocks = new List<Block>();
	bool hasFlags = true;   // false for a blocks.txt saved before the flags were kept

	// Cells along (north-south when the block faces direction 0), across, and levels up.
	// One cell, one level unless listed. Sizes marked "guess" come from the block's name
	// and weren't contradicted by the runs, but no run drove all of their cells.
	static readonly Dictionary<string, int[]> Sizes = new Dictionary<string, int[]>
	{
		["RoadMainGTCurve2"] = new[] { 2, 2, 1 },
		["RoadMainGTCurve3"] = new[] { 3, 3, 1 },
		["RoadMainGTCurve4"] = new[] { 4, 4, 1 },                     // guess
		["RoadMainGTDiag2x2"] = new[] { 2, 2, 1 },
		["RoadMainGTDiag2x2Mirror"] = new[] { 2, 2, 1 },
		["RoadMainGTDiag2x2Tilt"] = new[] { 2, 2, 1 },
		["RoadMainGTDiag3x2Mirror"] = new[] { 3, 2, 1 },              // guess
		["RoadMainGTDiag4x3Mirror"] = new[] { 4, 3, 1 },              // guess
		["RoadMainGTDiag4x3"] = new[] { 4, 3, 1 },
		["RoadMainYShapedDiag2"] = new[] { 2, 3, 1 },
		["RoadMainSlopeStraight"] = new[] { 1, 1, 2 },
		["RoadMainBiSlopeStart"] = new[] { 2, 1, 2 },
		["RoadStretchSlope"] = new[] { 1, 1, 2 },
		["RoadTiltGTCurve2"] = new[] { 2, 2, 1 },
		["RoadTiltGTCurve3"] = new[] { 3, 3, 1 },                     // guess
		["RoadTiltGTCurve2DownRight"] = new[] { 2, 2, 2 },
		["RoadTiltTransition2Left"] = new[] { 2, 1, 1 },
		["RoadTiltTransition2DiagLeft"] = new[] { 2, 2, 1 },
		["RoadTiltTransition2DiagRight"] = new[] { 2, 2, 1 },
		["PlatformLoopStart"] = new[] { 1, 1, 4 },
		["PlatformGTCurve2Wall2"] = new[] { 2, 2, 2 },
		["PlatformGTCurve3Wall2"] = new[] { 3, 3, 2 },
		["PlatformGTCurve3Wall4"] = new[] { 3, 3, 4 },
		["PlatformWall2"] = new[] { 1, 1, 2 },
		["PlatformWall4"] = new[] { 1, 1, 4 },
		["PlatformWallPub2"] = new[] { 1, 1, 2 },
		["PlatformToRoad2"] = new[] { 2, 1, 1 },
		["PlatformToRoad2Mirror"] = new[] { 2, 1, 1 },
		// from other maps, by their names; not yet checked against a run
		["RoadMainGTCurve5"] = new[] { 5, 5, 1 },                     // guess
		["RoadMainGTDiag3x2"] = new[] { 3, 2, 1 },                    // guess
		["RoadMainBiSlopeEnd"] = new[] { 2, 1, 2 },                   // guess
		["RoadDirtGTCurve2"] = new[] { 2, 2, 1 },                     // guess
		["RoadDirtGTCurve3"] = new[] { 3, 3, 1 },                     // guess
		// A01-Race's circuit: its slopes drop two levels a cell
		["CircuitSlopeStart"] = new[] { 1, 1, 2 },
		["CircuitSlopeEnd"] = new[] { 1, 1, 2 },
		["CircuitSlopeStraight"] = new[] { 1, 1, 2 },
		["CircuitBorderSlopeStartLeft"] = new[] { 1, 1, 2 },
		["CircuitBorderSlopeStartRight"] = new[] { 1, 1, 2 },
		["CircuitBorderSlopeEndLeft"] = new[] { 1, 1, 2 },
		["CircuitBorderSlopeEndRight"] = new[] { 1, 1, 2 },
		["CircuitBorderSlopeStraightLeft"] = new[] { 1, 1, 2 },
		["CircuitBorderSlopeStraightRight"] = new[] { 1, 1, 2 },
		["CircuitBorderGTCurve2In"] = new[] { 2, 2, 1 },
		["CircuitBorderGTCurve2Out"] = new[] { 2, 2, 1 },
		["CircuitBorderSlopeStraightTop"] = new[] { 1, 1, 2 },        // guess
		["CircuitBorderSlopeCornerOutLeftTop"] = new[] { 1, 1, 2 },   // guess
		["CircuitBorderSlopeCornerOutRightTop"] = new[] { 1, 1, 2 },  // guess
		// C08-Obstacle's slopes climb a level a cell, so each is a level taller than it is long
		["RoadMainGTDiag2x2Slope"] = new[] { 2, 2, 3 },
		["RoadMainGTDiag2x2SlopeMirror"] = new[] { 2, 2, 3 },
		["RoadMainGTDiag3x2Slope"] = new[] { 3, 2, 4 },
		["RoadMainGTDiag4x3Slope"] = new[] { 4, 3, 5 },
		["RoadMainGTDiag4x3SlopeMirror"] = new[] { 4, 3, 5 },
		["HolePillarSlope"] = new[] { 1, 1, 2 },
		["RoadMainTurboUp"] = new[] { 1, 1, 2 },
		["RoadTiltGTCurve2DownLeft"] = new[] { 2, 2, 2 },
		["RoadTiltGTCurve2UpLeft"] = new[] { 2, 2, 2 },
		["RoadTiltGTCurve2UpRight"] = new[] { 2, 2, 2 },
		// D12-Speed's loops: the curve at the top of a wall, driven upside down
		["PlatformLoopEnd"] = new[] { 1, 1, 4 },
		["PlatformGTCurve2Wall4"] = new[] { 2, 2, 4 },
		["LoopRight"] = new[] { 2, 3, 11 },   // a quarter-pipe that turns right as it climbs ten levels
		// D13-Race's dirt roads
		["RoadDirtHighGTCurve3"] = new[] { 3, 3, 1 },
		["RoadDirtHillSlopeGT2"] = new[] { 2, 2, 1 },
		["RoadDirtHillSlopeGT2Bis"] = new[] { 2, 2, 1 },
		["RoadDirtToRoadDirtHigh2"] = new[] { 2, 1, 1 },
		// B03-Race's dirt slope: two cells long and two levels up, as on A02-Race and D13-Race
		["RoadDirtHillSlope2"] = new[] { 2, 1, 3 },
	};
	// Drivable blocks the runs showed are one cell (Dirt and the Circuit blocks are ground
	// and floor that the car drives on top of).
	static readonly HashSet<string> OneCell = new HashSet<string>
	{
		"RoadMain", "RoadMainStartLine", "RoadMainFinishLine", "RoadMainCheckpoint", "RoadMainCheckpointLeft",
		"RoadMainCheckpointRight", "RoadMainTurbo", "RoadMainSlopeBase", "RoadStretch", "RoadTiltStraight",
		"RoadTiltCornerDownLeft", "RoadTiltCornerDownRight", "RoadTiltCornerUpLeft", "RoadTiltCornerUpRight",
		"PlatformToRoad", "PlatformWall1", "PlatformWallBorder", "TubeRoad", "TubeRoadCross",
		"HolePillar2Front", "HolePillar3", "HolePillarTilt",
		"PlatformCheckpoint", "PlatformToRoadMain", "CircuitBase", "CircuitBorderStraight", "CircuitBorderCornerIn",
		"CircuitBorderCornerOut", "Dirt", "DirtBorder", "DirtHill", "RoadDirtCheckpoint", "RoadDirtToRoad",
		"RoadDirtToRoadGrass", "RoadDirtFenceStraight", "RoadDirtToRoadDirtHigh",
		"HolePillar", "PlatformTurbo", "RoadMainSlopeUBottom", "DirtClip", "RoadDirt", "RoadDirtHigh",
		"RoadDirtHighCheckpoint", "RoadDirtHighFenceStraight", "RoadDirtHighToRoad", "RoadDirtHillSlope",
		"RoadDirtHillTiltCornerLeft", "RoadDirtHillTiltCornerRight", "RoadDirtHillTiltStraight",
		"RoadDirtToRoadDirtHighBridge", "RoadDirtWave_x1",
		"ControlRoadGlass",
	};

	// Levels a block reaches below its own. The dirt roads (apart from the high ones) are
	// driven a level below where the map puts them, and a dirt hill slopes down two levels
	// to the dirt at its foot: so A02-Race's and D13-Race's runs show.
	static int Below(string name)
	{
		if(name == "DirtHill") return 2;
		if(name.StartsWith("RoadDirt") && !name.StartsWith("RoadDirtHigh")) return 1;
		return 0;
	}

	public static Kind KindOf(string name)
	{
		if(name.StartsWith("TubeRoad")) return Kind.TubeRoad;
		if(name.StartsWith("RoadDirt") || (name.StartsWith("Dirt") && !name.StartsWith("DirtDeadend"))) return Kind.Dirt;
		if(name.StartsWith("Circuit")) return Kind.Platform;   // the circuit's flat floor, its curbs and slopes
		if(name.StartsWith("Platform") || name.StartsWith("Loop")) return Kind.Platform;
		// The glass road joins itself in straights and corners, cell by cell, a level above
		// the road beside it. Which of those a cell is isn't read yet, so it counts as floor
		// all over, like a platform: a run drives 226 m of it on the editor-built Long Test.
		if(name.StartsWith("ControlRoad")) return Kind.Platform;
		if(name.StartsWith("RoadTilt") || name == "HolePillarTilt" || name.EndsWith("Tilt")) return Kind.Banked;
		if(name.StartsWith("Road") || name.StartsWith("HolePillar")) return Kind.Road;
		return Kind.None;
	}
	public static bool Drivable(string name) { return KindOf(name) != Kind.None; }
	public static bool Sized(string name) { return Sizes.ContainsKey(name) || OneCell.Contains(name); }

	// The start, checkpoints and finish, by their block's name.
	public static string Role(string name)
	{
		if(name.Contains("StartLine")) return "start";
		if(name.Contains("FinishLine")) return "finish";
		if(name.Contains("Checkpoint")) return "checkpoint";
		return null;
	}

	// The cells a block covers, from its lowest corner: x0, z0 (inclusive) to x1, z1
	// (exclusive), and its levels, y0 to y1 (exclusive).
	public static void Footprint(Block b, out int x0, out int z0, out int x1, out int z1, out int y0, out int y1)
	{
		int[] s;
		if(!Sizes.TryGetValue(b.name, out s)) s = new[] { 1, 1, 1 };
		int along = s[0], across = s[1];
		int w = b.dir % 2 == 0 ? across : along, l = b.dir % 2 == 0 ? along : across;
		x0 = b.x; z0 = b.z; x1 = b.x + w; z1 = b.z + l; y0 = b.y - Below(b.name); y1 = b.y + s[2];
	}

	// The drivable block types this map uses that aren't in the size table.
	public List<string> Unsized()
	{
		return blocks.Select(b => b.name).Where(n => Drivable(n) && !Sized(n)).Distinct().OrderBy(n => n).ToList();
	}

	// --- the road on each block ------------------------------------------------------
	//
	// Where the road runs inside a block, as a center line and a width. The game keeps
	// its blocks' shapes in its own packed files, so these are modeled and checked against
	// the runs instead:
	//   a straight runs down the middle of the block, end to end;
	//   a curve (GTCurve2 to 5, and the one-cell banked corners) is a quarter circle around
	//     one corner of the block, entering and leaving at the middle of the cells next to
	//     the opposite corner, so its radius is half a cell short of the block's size;
	//   a diagonal (GTDiag, and the banked Transition2Diag) is an S-bend that moves the road
	//     across by the block's width less one cell over its length;
	//   a fork (YShapedDiag2, two cells long and three across) is two of those S-bends from
	//     one stem, at the middle of one end, to the cells either side of the middle at the
	//     other: Long Swirly has two, and its run drives one branch of each, a different one;
	//   platforms, the circuit's floor and open dirt are surface all over.
	// A dirt road is a road like any other where its shape is known. The fenced straights,
	// checkpoints, slopes and the pieces that join one kind of road to another run straight
	// through their block; the dirt GTCurve blocks and one-cell corners fit the curves' rule
	// (eleven of them on A02-Race, B03-Race and D13-Race, low and high). So the line can't
	// cut through a fence or across the inside of a high curve, which B03-Race showed it
	// did while every dirt block was surface. The dirt roads banked along a hill, the
	// diagonals and the junctions are surface still: no run has shown their shape.
	// Each shape is drawn for a block facing direction 0, then turned with the block a
	// quarter turn per direction. Which way it starts, and whether it's mirrored, was
	// fitted to the runs: all eight GTCurve blocks on the four maps, flat and banked, sizes
	// 2 to 5, facing all four ways, fit one rule, and so do all nine diagonals, with the
	// Mirror ones (and Transition2DiagRight) mirrored. The four banked corners have one
	// block each, so theirs are fitted one by one. C08-Obstacle's climbing diagonals fit the
	// diagonals' rule, and its four banked GTCurve2 blocks (DownLeft, DownRight, UpLeft and
	// UpRight) each turn the way the banked corner of the same name does.
	//
	// The width: on a straight, the car's center stays within about 11 m of the center
	// line (the road is about two-thirds of a cell wide), and the records hold up to 11.7 m
	// inside a curve's center line, a wheel on the curb, so road counts 12 m each side.
	// Runs go 14 to 16 m out on banked road and in the tube, so those count the whole cell.
	public const float RoadHalfWidth = 12f;

	enum Shape { Surface, Straight, Curve, Diagonal, Fork }

	// Dirt roads that run straight through their block, from one end to the other.
	static readonly HashSet<string> DirtStraights = new HashSet<string>
	{
		"RoadDirtFenceStraight", "RoadDirtHighFenceStraight", "RoadDirtCheckpoint", "RoadDirtHighCheckpoint",
		"RoadDirtToRoad", "RoadDirtToRoadGrass", "RoadDirtHighToRoad", "RoadDirtToRoadDirtHigh", "RoadDirtToRoadDirtHigh2",
		"RoadDirtHillSlope", "RoadDirtHillSlope2", "RoadDirtWave_x1",
	};

	static Shape ShapeOf(string name)
	{
		Kind k = KindOf(name);
		if(k == Kind.Platform) return Shape.Surface;
		if(k == Kind.Dirt)
		{
			if(name.StartsWith("RoadDirt") && name.Contains("GTCurve")) return Shape.Curve;
			return DirtStraights.Contains(name) ? Shape.Straight : Shape.Surface;
		}
		if(name.Contains("GTCurve") || name.StartsWith("RoadTiltCorner")) return Shape.Curve;
		if(name.Contains("GTDiag") || name.Contains("Transition2Diag")) return Shape.Diagonal;
		if(name == "RoadMainYShapedDiag2") return Shape.Fork;
		return Shape.Straight;
	}

	// RoadMain and the plain dirt roads (RoadDirt, RoadDirtHigh) take their shape from the
	// blocks around them, and the map's flags say which: variant 3 is a straight, 1 a road
	// end, and 2 a one-cell corner, which fits the curves' rule (D02-Race has two of
	// tarmac, facing opposite ways, and D13-Race four of dirt). A plain dirt road of any
	// other variant (a junction) is left as surface.
	static bool IsCorner(Block b) { return (b.name == "RoadMain" || b.name == "RoadDirt" || b.name == "RoadDirtHigh") && b.Variant == 2; }

	static Shape ShapeOf(Block b)
	{
		if(IsCorner(b)) return Shape.Curve;
		if(b.name == "RoadDirt" || b.name == "RoadDirtHigh") return b.Variant == 3 || b.Variant == 1 ? Shape.Straight : Shape.Surface;
		return ShapeOf(b.name);
	}

	// Platforms, the circuit's floor and open dirt: drivable all over the block.
	public static bool IsSurface(Block b) { return ShapeOf(b) == Shape.Surface; }

	// A road that splits in two. Its center line runs from the end of one branch to the
	// stem, which is the line's middle point, and on to the end of the other branch.
	public static bool IsFork(Block b) { return ShapeOf(b) == Shape.Fork; }

	// Dirt and hills, not a dirt road.
	public static bool IsOpenDirt(string name) { return name.StartsWith("Dirt") && Drivable(name); }

	// A road with a border along it: tarmac, flat or banked, and the tube. The game's
	// lateral-contact flag goes up along these (see Punish.cs), and a run stays inside
	// them. A dirt road isn't one here: the records on A02-Race and B03-Race drive the
	// dirt beside five kinds of dirt road, in the road's own cell.
	public static bool HasBorders(Block b)
	{
		Kind k = KindOf(b.name);
		return (k == Kind.Road || k == Kind.Banked || k == Kind.TubeRoad) && !IsSurface(b);
	}

	// How far the car's center can be from the center line and still be on the road.
	public static float HalfWidth(string name)
	{
		Kind k = KindOf(name);
		return k == Kind.Banked || k == Kind.TubeRoad ? CellSize / 2 : RoadHalfWidth;
	}

	// The quarter turns and mirroring that put a block's shape where a block facing
	// direction 0 has it, for the blocks that differ from their shape's rule.
	static readonly Dictionary<string, int[]> Turns = new Dictionary<string, int[]>
	{
		["RoadTiltGTCurve2DownRight"] = new[] { 3, 0 },
		["RoadTiltGTCurve2UpLeft"] = new[] { 2, 1 },
		["RoadTiltGTCurve2UpRight"] = new[] { 1, 1 },
		["RoadTiltCornerDownLeft"] = new[] { 3, 1 },
		["RoadTiltCornerDownRight"] = new[] { 3, 0 },
		["RoadTiltCornerUpLeft"] = new[] { 2, 1 },
		["RoadTiltCornerUpRight"] = new[] { 1, 1 },
	};

	static int[] TurnOf(Block b)
	{
		int[] t;
		if(Turns.TryGetValue(b.name, out t)) return t;
		Shape s = ShapeOf(b);
		if(s == Shape.Curve) return new[] { 3, 1 };
		if(s == Shape.Diagonal) return new[] { 2, b.name.Contains("Mirror") || b.name.EndsWith("DiagRight") ? 1 : 0 };
		return new[] { 0, 0 };
	}

	// The center line of a block facing direction 0, in meters from the middle of its
	// footprint: a across (x), b along (z). Null for surface.
	static List<float[]> Line0(Block b)
	{
		int[] s;
		if(!Sizes.TryGetValue(b.name, out s)) s = new[] { 1, 1, 1 };
		float W = s[1] * CellSize, L = s[0] * CellSize;
		List<float[]> line = new List<float[]>();
		switch(ShapeOf(b))
		{
			case Shape.Surface: return null;
			case Shape.Curve:
			{
				int n = s[0];                                   // GTCurve blocks are n by n; corners one cell
				double r = (n - 0.5) * CellSize;
				for(int i = 0; i <= 45; i++)
				{
					double a = Math.PI / 2 + Math.PI / 2 * i / 45;
					line.Add(new[] { (float)(W / 2 + r * Math.Cos(a)), (float)(-L / 2 + r * Math.Sin(a)) });
				}
				break;
			}
			case Shape.Diagonal:
				for(int i = 0; i <= 40; i++)
				{
					float along = -L / 2 + L * i / 40;
					line.Add(new[] { -W / 2 + CellSize / 2 + (W - CellSize) * (1 - (float)Math.Cos(Math.PI * i / 40)) / 2, along });
				}
				break;
			case Shape.Fork:
				// one branch from its end to the stem, then the other from the stem to its end
				for(int side = -1; side <= 1; side += 2)
					for(int i = side < 0 ? 0 : 1; i <= 40; i++)
					{
						float t = side < 0 ? 1 - i / 40f : i / 40f;   // 0 at the stem, 1 at the branch's end
						line.Add(new[] { side * CellSize * (1 - (float)Math.Cos(Math.PI * t)) / 2, L / 2 - L * t });
					}
				break;
			default:
				line.Add(new[] { 0f, -L / 2 }); line.Add(new[] { 0f, L / 2 });
				break;
		}
		return line;
	}

	readonly Dictionary<Block, List<float[]>> lines = new Dictionary<Block, List<float[]>>();

	// A block's road center line in world meters (x, z), or null for surface.
	public List<float[]> CenterLine(Block b)
	{
		List<float[]> world;
		if(lines.TryGetValue(b, out world)) return world;
		List<float[]> line = Line0(b);
		if(line != null)
		{
			int x0, z0, x1, z1, y0, y1;
			Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			float cx = (x0 + x1) * CellSize / 2, cz = (z0 + z1) * CellSize / 2;
			int[] turn = TurnOf(b);
			world = new List<float[]>();
			foreach(float[] p in line)
			{
				float a = turn[1] == 1 ? -p[0] : p[0], c = p[1];
				for(int q = 0; q < (turn[0] + b.dir) % 4; q++) { float t = a; a = -c; c = t; }
				world.Add(new[] { cx + a, cz + c });
			}
		}
		lines[b] = world;
		return world;
	}

	// --- the rays ----------------------------------------------------------------------

	Dictionary<long, List<Block>> byCell;   // drivable blocks by cell and level

	// Readies the blocks for the rays: every block's road worked out once, so cars on
	// several threads only read them.
	//
	// Open dirt is road all over, but not in a cell where a road with borders stands on it
	// (within a level, as the map's line has it): there the road's own edge is the edge,
	// and the dirt beside it is behind the border. An editor-built map can have dirt under
	// every cell: on Long Swirly the rays read 100 m nearly everywhere while that dirt
	// counted, and the side rays read 12 m and 16 m at the middle once it didn't.
	public void Prepare()
	{
		byCell = new Dictionary<long, List<Block>>();
		Dictionary<long, List<int[]>> bordered = new Dictionary<long, List<int[]>>();   // by x, z: the levels of each road with borders there
		foreach(Block b in blocks.Where(b => Drivable(b.name) && HasBorders(b)))
		{
			int x0, z0, x1, z1, y0, y1;
			Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			for(int x = x0; x < x1; x++)
				for(int z = z0; z < z1; z++)
				{
					List<int[]> there;
					if(!bordered.TryGetValue(Key(x, 0, z), out there)) bordered[Key(x, 0, z)] = there = new List<int[]>();
					there.Add(new[] { y0, y1 });
				}
		}
		foreach(Block b in blocks.Where(b => Drivable(b.name)))
		{
			CenterLine(b);
			int x0, z0, x1, z1, y0, y1;
			Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			bool dirt = IsOpenDirt(b.name);
			for(int x = x0; x < x1; x++)
				for(int z = z0; z < z1; z++)
				{
					List<int[]> roads;
					if(dirt && bordered.TryGetValue(Key(x, 0, z), out roads) && roads.Any(r => r[0] <= y1 && y0 <= r[1])) continue;
					for(int y = y0; y < y1; y++)
					{
						List<Block> here;
						if(!byCell.TryGetValue(Key(x, y, z), out here)) byCell[Key(x, y, z)] = here = new List<Block>();
						here.Add(b);
					}
				}
		}
	}

	// Whether a point is on a block's road, at about the car's height (y in meters): the
	// blocks at its level, the level below (the Check's rule) or the one above (a slope
	// rising ahead). Grass, a jump's gap and anything beside the road are off it.
	public bool OnRoadAt(float x, float y, float z)
	{
		int cx = (int)Math.Floor(x / CellSize), cz = (int)Math.Floor(z / CellSize), level = (int)Math.Floor((y - 1f) / LevelHeight);
		for(int l = level - 1; l <= level + 1; l++)
		{
			List<Block> here;
			if(byCell.TryGetValue(Key(cx, l, cz), out here) && here.Any(b => OnRoad(b, x, z))) return true;
		}
		return false;
	}

	// One ray (see Sensors.Rays): meters of road from (x, y, z) in direction (dx, dz),
	// up to Sensors.RayReach; 0 if the point itself is off the road.
	public float Cast(float x, float y, float z, float dx, float dz)
	{
		if(byCell == null) Prepare();
		if(!OnRoadAt(x, y, z)) return 0f;
		float m = 0;
		while(m < Sensors.RayReach && OnRoadAt(x + dx * (m + Sensors.RayStep), y, z + dz * (m + Sensors.RayStep))) m += Sensors.RayStep;
		return m;
	}

	// Whether a point over a block is on its road.
	public bool OnRoad(Block b, float x, float z)
	{
		List<float[]> line = CenterLine(b);
		if(line == null) return true;
		float half = HalfWidth(b.name), best = float.MaxValue;
		for(int i = 1; i < line.Count; i++)
		{
			float ax = line[i - 1][0], az = line[i - 1][1], dx = line[i][0] - ax, dz = line[i][1] - az;
			float t = Math.Max(0, Math.Min(1, ((x - ax) * dx + (z - az) * dz) / Math.Max(1e-6f, dx * dx + dz * dz)));
			float ex = x - ax - t * dx, ez = z - az - t * dz;
			best = Math.Min(best, ex * ex + ez * ez);
		}
		return best <= half * half;
	}

	// --- reading ---------------------------------------------------------------------

	// The blocks of a map (.Challenge.Gbx) or of the map inside a replay (.Replay.Gbx).
	public static TrackBlocks Read(string path)
	{
		byte[] file = File.ReadAllBytes(path);
		byte[] body = GbxReplay.Body(file, 0);
		if(BitConverter.ToUInt32(body, 0) == 0x03093002)   // a replay: its map is the body's first chunk, a whole .Gbx
		{
			int size = BitConverter.ToInt32(body, 4);
			byte[] map = new byte[size];
			Array.Copy(body, 8, map, 0, size);
			body = GbxReplay.Body(map, 0);
		}
		return FromMapBody(body);
	}

	// Chunk 0x0304301F of the map's body: who made it, its name, its size, then every block.
	static TrackBlocks FromMapBody(byte[] body)
	{
		int at = -1;
		for(int i = 0; i + 4 <= body.Length; i++)
			if(BitConverter.ToUInt32(body, i) == 0x0304301F) { at = i + 4; break; }
		if(at < 0) throw new InvalidDataException("no block list found in the map");

		Lookback rd = new Lookback(body, at);
		rd.Ident();                                  // uid, environment, author
		TrackBlocks t = new TrackBlocks { map = rd.String() };
		rd.Ident();                                  // the decoration (mood)
		rd.Int(); rd.Int(); rd.Int();                // the map's size in cells
		rd.Int();                                    // needs unlocking
		int version = rd.Int();
		int count = rd.Int();
		List<int> refs = new List<int>();            // per block: its name, as a lookback reference
		HashSet<uint> nodes = new HashSet<uint>();
		List<Block> read = new List<Block>();
		while(read.Count < count)
		{
			int name = rd.LookbackRef();
			Block b = new Block { dir = rd.Byte(), x = rd.Byte(), y = rd.Byte(), z = rd.Byte() };
			uint flags = version > 0 ? (uint)rd.Int() : rd.UShort();
			if(flags == 0xFFFFFFFF) continue;        // an empty entry, not counted
			if((flags & 0x8000) != 0)                // a block with its own skin (a sign's picture)
			{
				rd.LookbackRef();                    // the skin's author
				rd.SkipNode(nodes);
			}
			if((flags & 0x100000) != 0) rd.SkipNode(nodes);   // waypoint properties
			b.flags = flags;
			refs.Add(name);
			read.Add(b);
		}
		// Each name is written out the first time and referred to by number after. The
		// numbers count from strings written before this chunk too, so find how many there
		// were: the count that makes every block's name one of the environment's blocks.
		for(int before = 0; before <= 64; before++)
		{
			List<string> names = refs.Select(r => rd.Resolve(r, before)).ToList();
			if(Named(t, read, names)) return t;
		}
		// A map made in the game's editor lists the blocks it uses before this chunk, so
		// their names are written there and only referred to here. Read with the strings
		// written before the chunk too.
		List<string> earlier = WrittenBefore(body, at - 4);
		if(Named(t, read, refs.Select(r => rd.Resolve(r, earlier)).ToList())) return t;
		throw new InvalidDataException("couldn't match the block names (only Stadium maps are read)");
	}

	// Gives the blocks their names, if every name is one of the environment's blocks.
	static bool Named(TrackBlocks t, List<Block> read, List<string> names)
	{
		if(!names.All(n => n != null && n.StartsWith("Stadium"))) return false;
		for(int i = 0; i < read.Count; i++)
		{
			read[i].name = names[i].Substring("Stadium".Length);
			t.blocks.Add(read[i]);
		}
		return true;
	}

	// The lookback strings written in a body before a place, in order. One is written as
	// a marker (0x40000000 or 0x80000000), its length, then its text.
	static List<string> WrittenBefore(byte[] body, int end)
	{
		List<string> found = new List<string>();
		for(int i = 0; i + 8 < end; i++)
		{
			uint v = BitConverter.ToUInt32(body, i);
			if(v != 0x40000000 && v != 0x80000000) continue;
			int n = BitConverter.ToInt32(body, i + 4);
			if(n < 1 || n > 200 || i + 8 + n > end) continue;
			bool text = true;
			for(int k = 0; k < n && text; k++) text = body[i + 8 + k] >= 0x20 && body[i + 8 + k] != 0x7F;
			if(!text) continue;
			found.Add(Encoding.UTF8.GetString(body, i + 8, n));
			i += 8 + n - 1;
		}
		return found;
	}

	// Reads strings and numbers from a .Gbx body, keeping its lookback strings: a string
	// written once and referred to by number afterwards.
	class Lookback
	{
		readonly byte[] d;
		int pos;
		readonly List<string> written = new List<string>();   // new strings, in order
		bool first = true;
		public Lookback(byte[] d, int pos) { this.d = d; this.pos = pos; }
		public byte Byte() { return d[pos++]; }
		public ushort UShort() { ushort v = BitConverter.ToUInt16(d, pos); pos += 2; return v; }
		public int Int() { int v = BitConverter.ToInt32(d, pos); pos += 4; return v; }
		public string String() { int n = Int(); string s = Encoding.UTF8.GetString(d, pos, n); pos += n; return s; }
		public void Ident() { LookbackRef(); LookbackRef(); LookbackRef(); }

		// Reads one lookback string. Returns a key for Resolve: negative for a string written
		// here, positive for a reference by number, 0 for none or a built-in id.
		public int LookbackRef()
		{
			uint v = (uint)Int();
			// the body's first lookback string has the lookback version (3) before it; an
			// earlier chunk usually had it, but not always
			if(first && (v == 2 || v == 3)) v = (uint)Int();
			first = false;
			if(v == 0xFFFFFFFF) return 0;
			if((v & 0xC0000000) == 0) return 0;      // a built-in id (a number, not a string)
			if((v & 0x3FFFFFFF) == 0)
			{
				written.Add(String());
				return -written.Count;
			}
			return (int)(v & 0x3FFFFFFF);
		}

		// The string for a key from LookbackRef, given how many strings were written
		// before reading started.
		public string Resolve(int key, int before)
		{
			if(key < 0) return written[-key - 1];
			if(key == 0) return null;
			int i = key - before - 1;
			return i >= 0 && i < written.Count ? written[i] : null;
		}

		// The same, given the strings themselves that were written before reading started.
		public string Resolve(int key, List<string> earlier)
		{
			if(key > 0 && key <= earlier.Count) return earlier[key - 1];
			return Resolve(key, earlier.Count);
		}

		// A node written in place (or a reference to one written before): skips its chunks
		// up to the end marker. Only the signs' pictures use these.
		public void SkipNode(HashSet<uint> seen)
		{
			uint index = (uint)Int();
			if(index == 0xFFFFFFFF || !seen.Add(index)) return;
			for(int i = pos; i + 4 <= d.Length; i++)
				if(BitConverter.ToUInt32(d, i) == 0xFACADE01) { pos = i + 4; return; }
			throw new InvalidDataException("a block's skin runs past the end of the map");
		}
	}

	// --- the track's file ------------------------------------------------------------

	public void Save(string folder)
	{
		Directory.CreateDirectory(folder);
		List<string> lines = new List<string> { "map " + map };
		lines.AddRange(blocks.Select(b => b.x + " " + b.y + " " + b.z + " " + b.dir + " " + b.name + " 0x" + b.flags.ToString("X")));
		File.WriteAllLines(Path.Combine(folder, FileName), lines, new UTF8Encoding(false));
	}

	public static TrackBlocks Load(string folder)
	{
		string path = Path.Combine(folder, FileName);
		if(!File.Exists(path)) return null;
		TrackBlocks t = new TrackBlocks();
		foreach(string line in File.ReadAllLines(path, Encoding.UTF8))
		{
			if(line.StartsWith("map ")) { t.map = line.Substring(4); continue; }
			string[] p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
			if(p.Length < 5) continue;
			Block b = new Block { x = int.Parse(p[0]), y = int.Parse(p[1]), z = int.Parse(p[2]), dir = int.Parse(p[3]), name = p[4] };
			if(p.Length > 5 && p[5].StartsWith("0x")) b.flags = uint.Parse(p[5].Substring(2), NumberStyles.HexNumber);
			else t.hasFlags = false;
			t.blocks.Add(b);
		}
		return t;
	}

	// The track's blocks: from blocks.txt, or else read from the world record's replay in
	// its folder and saved. Null if there is neither.
	public static TrackBlocks ForTrack(string folder)
	{
		TrackBlocks t = Load(folder);
		string replay = Path.Combine(folder, WorldRecord.ReplayFile);
		if(t != null && (t.hasFlags || !File.Exists(replay))) return t;   // a file saved before the flags were kept is read again
		if(!File.Exists(replay)) return null;
		try
		{
			t = Read(replay);
			t.Save(folder);
			Console.WriteLine("blocks: " + t.Describe() + ", read from the record's replay into " + Path.Combine(folder, FileName));
			return t;
		}
		catch(Exception e)
		{
			Console.WriteLine("blocks: couldn't read the map from {0} ({1})", replay, e.Message);
			return null;
		}
	}

	// Reads the blocks from a map or replay into its track's folder (named after the map)
	// and says what it found; for --game map, and after --game wr and --game route.
	public static void Import(string path, string folder)
	{
		TrackBlocks t;
		try { t = Read(path); }
		catch(Exception e)
		{
			Console.WriteLine("blocks: couldn't read the map's blocks from {0} ({1})", path, e.Message);
			return;
		}
		if(folder == null) folder = Tracks.PathOf(t.map);
		t.Save(folder);
		Console.WriteLine("blocks: " + t.Describe() + ", saved to " + Path.GetFullPath(Path.Combine(folder, FileName)));
		WorldRecord wr = WorldRecord.Load(folder);
		if(wr != null) Console.WriteLine("blocks: " + t.Check(wr));
		SaveMapLine(t, folder, wr);
	}

	public const string MapLineFile = "map_line.txt";

	// The line made from the blocks (see MapLine.cs; the track's record, if it has one, is
	// its guide where the blocks can't say), saved as map_line.txt, and as route.txt too
	// when the track has no line yet, so training can start from the map.
	public static void SaveMapLine(TrackBlocks t, string folder, WorldRecord wr)
	{
		string report;
		Route line;
		try { line = MapLine.Build(t, wr, out report); }
		catch(Exception e) { line = null; report = e.Message; }
		if(line == null)
		{
			Console.WriteLine("map line: couldn't make one: " + report);
			return;
		}
		string path = Path.Combine(folder, MapLineFile);
		line.Save(path);
		Console.WriteLine("map line: " + report + ", saved to " + Path.GetFullPath(path));
		string route = Tracks.Route(folder);
		if(!File.Exists(route))
		{
			line.Save(route);
			Console.WriteLine("map line: the track had no line, so this is its route.txt: training can start from the map alone");
		}
		else Console.WriteLine("map line: the track's own route.txt is kept; to train from the map's line instead, copy map_line.txt over it");
		if(wr != null) wr.Strays(line);
	}

	// How much of a run is over a drivable block at the car's height, and how much of that
	// is on the block's modeled road: a check on the block sizes and road shapes. A jump, a
	// cut across grass, or a wall ride at a cell's edge are off the blocks too, so a good
	// map still leaves a little; a block with the wrong size shows as a stretch the run
	// drives on that has no block under it, and a wrong shape as a stretch beside the road.
	public string Check(WorldRecord run)
	{
		Dictionary<long, List<Block>> cells = new Dictionary<long, List<Block>>();
		HashSet<long> columns = new HashSet<long>();
		foreach(Block b in blocks.Where(b => Drivable(b.name)))
		{
			int x0, z0, x1, z1, y0, y1;
			Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			for(int x = x0; x < x1; x++)
				for(int z = z0; z < z1; z++)
				{
					columns.Add(Key(x, 0, z));
					for(int y = y0; y < y1; y++)
					{
						List<Block> here;
						if(!cells.TryGetValue(Key(x, y, z), out here)) cells[Key(x, y, z)] = here = new List<Block>();
						here.Add(b);
					}
				}
		}
		float on = 0, onRoad = 0, off = 0, wrongHeight = 0;
		for(int i = 1; i < run.t.Count; i++)
		{
			float dx = run.x[i] - run.x[i - 1], dz = run.z[i] - run.z[i - 1];
			int steps = Math.Max(1, (int)Math.Sqrt(dx * dx + dz * dz));
			for(int k = 0; k < steps; k++)
			{
				float f = k / (float)steps;
				float x = run.x[i - 1] + dx * f, z = run.z[i - 1] + dz * f, y = run.y[i - 1] + (run.y[i] - run.y[i - 1]) * f;
				int cx = (int)Math.Floor(x / CellSize), cz = (int)Math.Floor(z / CellSize), level = (int)Math.Floor((y - 1f) / LevelHeight);
				float m = (float)Math.Sqrt(dx * dx + dz * dz) / steps;
				List<Block> at, below;
				cells.TryGetValue(Key(cx, level, cz), out at);
				cells.TryGetValue(Key(cx, level - 1, cz), out below);
				if(!columns.Contains(Key(cx, 0, cz))) off += m;
				else if(at != null || below != null)
				{
					on += m;
					if((at ?? new List<Block>()).Concat(below ?? new List<Block>()).Any(b => OnRoad(b, x, z))) onRoad += m;
				}
				else wrongHeight += m;
			}
		}
		float all = on + off + wrongHeight;
		return string.Format(CultureInfo.InvariantCulture,
			"the record ({0}) is over a block at its height for {1:0} of its {2:0} m ({3:0}%), and on the blocks' modeled road for {4:0} m ({5:0}%; {6:0} m beside it); {7:0} m over no block (jumps, grass, or a block bigger than its size here), {8:0} m above or below the blocks (mostly jumps)",
			run.player, on, all, 100 * on / Math.Max(1, all), onRoad, 100 * onRoad / Math.Max(1, all), on - onRoad, off, wrongHeight);
	}

	static long Key(int x, int y, int z) { return ((long)(x + 1000) * 4096 + (y + 1000)) * 4096 + (z + 1000); }

	public string Describe()
	{
		int drivable = blocks.Count(b => Drivable(b.name));
		string s = map + ": " + blocks.Count + " blocks, " + drivable + " of them drivable: road, dirt, platform, circuit or tube road";
		List<string> unsized = Unsized();
		if(unsized.Count > 0)
			s += "; taken as one cell, since their size isn't in Blocks.cs yet: " + string.Join(", ", unsized);
		return s;
	}
}
