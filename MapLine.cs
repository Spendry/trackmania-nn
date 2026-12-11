using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

// A line made from the map alone: the road from the start, through every checkpoint, to
// the finish, the shortest way the blocks allow. With it a track needs no run from anyone
// to start training: the map's line stands in for the line a person would have driven,
// and the world record, if there is one, stays the myth.
//
// The blocks' modeled roads (see Blocks.cs) are joined into a graph:
//   a road block is its center line, from one end to the other, with its middle marked;
//   a fork's line runs from one branch's end to the other's by way of the stem, at its
//     middle, so the stem is an end too, and a car that comes down one branch doesn't
//     turn round the fork's point to go back up the other;
//   road ends that meet, within a level of each other, are one junction;
//   platform, circuit and dirt cells join the cells beside them (within two levels, for
//     dirt hills), diagonally too where both cells beside the diagonal are there, and
//     join the road ends that run onto them; dirt and hills off the dirt road cost half
//     as much again a meter, so the line keeps to the road where there is one;
//   dirt with a road standing on it isn't open ground: the road is there, with its
//     fences, its curbs or the bank it is built on, so a road across dirt is driven from
//     its ends and not crossed from the side (a road a level or more above the dirt, on
//     pillars, leaves the dirt under it open);
//   walls are ridden: the car gets onto one from the floor only at the foot of a
//     quarter-pipe, and rides up and down the walls stacked there, along the walls beside
//     them, and over the top of a loop, which can be open for a cell;
//   a gap the map means you to cross is a jump: from an open end (a road end joined to
//     nothing, or the side of a platform with nothing beside it) to another open end
//     ahead of it that faces back toward it. A ramp (a slope block) can launch the car
//     up to three levels up. From anything else the car only carries as far as it falls
//     at top speed, so a jump can't go back up the way a ramp came down; and off the side
//     of a platform, a jump that needs more speed than a car keeps through a turn is only
//     taken going straight at it. Two road ends on the ground that face each other are a
//     drive across the grass between them. Off the top of a straight wall, the car can
//     jump along the wall's line to the next wall facing the same way.
// The search then goes from the start, the way the start block faces, through the
// checkpoints in the order that makes the line shortest, to the finish, without ever
// doubling back on the road it just came along.
//
// Where the blocks can't say which way the line goes, the track's record, if it has one,
// shows the way for that stretch (see Guide, further down); everywhere else the line is
// the map's own.
//
// On the four maps it was made on, the world records stay within 11 m of the line on
// A03-Race and within 27 m on D02-Race, and take the same jumps. A01-Race's circuit and
// A02-Race's dirt arena are open floor, and there the records take their own way across
// it, up to 51 m and 43 m from the line: inside the 90 m a run may stray. Four harder
// maps added the walls, loops and the speed rule: runs on C03-Acrobatic, C08-Obstacle and
// D12-Speed stay within 17, 13 and 51 m of their lines. B03-Race added the dirt roads
// (its record stays within 20 m of its line), and D13-Race the record as a guide: from
// the blocks alone its line drives under a ring that hangs 25 m up and cuts 99 m inside
// the record's way across the dirt, and with the record's jump and 426 m of its path
// the record stays within 28 m. Those are the only two places on the nine maps where
// the record changes the line.
public static class MapLine
{
	const float JumpCost = 1.2f;            // a meter in the air costs a little more than a meter of road
	const float OffRoadCost = 1.5f;         // a meter of dirt, hill or grass off the road
	const float TopSpeed = 77f;             // m/s, about the Stadium car's top speed
	const float TurnSpeed = 45f;            // m/s, the most a car keeps through a quarter turn on one cell (D02-Race's record: 47)
	const float JumpReach = 200f;           // meters, the longest jump looked for
	const double Cone = 25 * Math.PI / 180; // how far off straight ahead a landing may be, and off facing back
	const int MostExact = 12;               // up to this many checkpoints, the best order is found; past it, the nearest by road

	class Node
	{
		public float x, z;
		public int y0, y1;                  // levels
		public TrackBlocks.Block block;
		public bool cell;                   // a surface cell (else a road end or a road's middle)
		public float slow = 1f;             // cost per meter, for surface cells
		public List<int[]> forks;           // for a fork's stem: its two branches' ends, which don't follow one another
		public readonly List<Edge> edges = new List<Edge>();
	}

	class Edge
	{
		public int to;
		public float cost;
		public List<float[]> line;          // the road between, from this node to the next (null: straight)
		public bool jump;
		public float hx, hz, need;          // a jump off the side of a floor: the way it leaves, and the speed it needs (m/s)
	}

	class End { public int node; public float x, z, heading; public int y0, y1; public TrackBlocks.Block block; }

	// The map's line, with its checkpoints (the finish last, as in a recorded line). Null,
	// with why in report, if the blocks don't join from the start to the finish. The
	// track's record, if there is one, is its guide where the blocks can't say (see Guide).
	public static Route Build(TrackBlocks t, WorldRecord record, out string report)
	{
		List<Node> nodes = new List<Node>();
		List<End> ends = new List<End>();
		Dictionary<long, int> cells = new Dictionary<long, int>();
		List<KeyValuePair<string, int>> roles = new List<KeyValuePair<string, int>>();
		HashSet<string> cpBlocks = new HashSet<string>();
		Dictionary<long, List<int>> cellsAt = new Dictionary<long, List<int>>();   // by x, z
		List<int[]> roadEdges = new List<int[]>();                                // from, to, index into roadLines
		List<List<float[]>> roadLines = new List<List<float[]>>();
		Dictionary<long, List<int[]>> roadsOn = new Dictionary<long, List<int[]>>();   // by x, z: the levels of each road there
		List<int[]> stems = new List<int[]>();                                    // each fork's stem and its two branches' ends

		foreach(TrackBlocks.Block b in t.blocks.Where(b => TrackBlocks.Drivable(b.name) && (b.name.StartsWith("RoadDirt") || !TrackBlocks.IsSurface(b))))
		{
			int x0, z0, x1, z1, y0, y1;
			TrackBlocks.Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			for(int x = x0; x < x1; x++)
				for(int z = z0; z < z1; z++)
				{
					List<int[]> there;
					if(!roadsOn.TryGetValue(Key(x, 0, z), out there)) roadsOn[Key(x, 0, z)] = there = new List<int[]>();
					there.Add(new[] { y0, y1 });
				}
		}

		foreach(TrackBlocks.Block b in t.blocks.Where(b => TrackBlocks.Drivable(b.name)))
		{
			int x0, z0, x1, z1, y0, y1;
			TrackBlocks.Footprint(b, out x0, out z0, out x1, out z1, out y0, out y1);
			string role = TrackBlocks.Role(b.name);
			bool firstOfRole = role != "checkpoint" || cpBlocks.Add(b.x + " " + b.y + " " + b.z);
			if(TrackBlocks.IsSurface(b))
			{
				bool ground = b.name.StartsWith("Dirt");   // dirt and hills, not a dirt road
				for(int x = x0; x < x1; x++)
					for(int z = z0; z < z1; z++)
					{
						if(ground && RoadAt(roadsOn, x, z, y0, y1)) continue;   // a road stands on it
						long key = Key(x, y0, z);
						int id;
						if(!cells.TryGetValue(key, out id))
						{
							id = nodes.Count;
							bool road = b.name.StartsWith("RoadDirt") || TrackBlocks.KindOf(b.name) == TrackBlocks.Kind.Platform;
							nodes.Add(new Node { x = (x + 0.5f) * TrackBlocks.CellSize, z = (z + 0.5f) * TrackBlocks.CellSize,
								y0 = y0, y1 = y1, block = b, cell = true, slow = road ? 1f : OffRoadCost });
							cells[key] = id;
							List<int> col;
							if(!cellsAt.TryGetValue(Key(x, 0, z), out col)) cellsAt[Key(x, 0, z)] = col = new List<int>();
							col.Add(id);
						}
						if(role != null && firstOfRole) { roles.Add(new KeyValuePair<string, int>(role, id)); firstOfRole = false; }
					}
				continue;
			}
			List<float[]> line = t.CenterLine(b);
			int half = line.Count > 2 ? line.Count / 2 : -1;
			float[] mid = half >= 0 ? line[half] : new[] { (line[0][0] + line[1][0]) / 2, (line[0][1] + line[1][1]) / 2 };
			List<float[]> first = half >= 0 ? line.Take(half + 1).ToList() : new List<float[]> { line[0], mid };
			List<float[]> second = half >= 0 ? line.Skip(half).ToList() : new List<float[]> { mid, line[line.Count - 1] };
			int a = nodes.Count, m = a + 1, e = a + 2;
			foreach(float[] p in new[] { line[0], mid, line[line.Count - 1] })
				nodes.Add(new Node { x = p[0], z = p[1], y0 = y0, y1 = y1, block = b });
			roadLines.Add(first); roadEdges.Add(new[] { a, m, roadLines.Count - 1 });
			roadLines.Add(second); roadEdges.Add(new[] { m, e, roadLines.Count - 1 });
			float[] l0 = line[0], l1 = line[1], ln = line[line.Count - 1], lm = line[line.Count - 2];
			ends.Add(new End { node = a, x = l0[0], z = l0[1], heading = (float)Math.Atan2(l0[1] - l1[1], l0[0] - l1[0]), y0 = y0, y1 = y1, block = b });
			ends.Add(new End { node = e, x = ln[0], z = ln[1], heading = (float)Math.Atan2(ln[1] - lm[1], ln[0] - lm[0]), y0 = y0, y1 = y1, block = b });
			if(role != null && firstOfRole) roles.Add(new KeyValuePair<string, int>(role, m));
			if(TrackBlocks.IsFork(b))
			{
				float[] next = line[half + 1];
				ends.Add(new End { node = m, x = mid[0], z = mid[1], heading = (float)Math.Atan2(mid[1] - next[1], mid[0] - next[0]), y0 = y0, y1 = y1, block = b });
				stems.Add(new[] { m, a, e });
			}
		}

		// Road ends that meet are one junction.
		int[] parent = Enumerable.Range(0, nodes.Count).ToArray();
		Func<int, int> find = null;
		find = i => parent[i] == i ? i : (parent[i] = find(parent[i]));
		for(int i = 0; i < ends.Count; i++)
			for(int j = i + 1; j < ends.Count; j++)
				if(Dist(ends[i].x, ends[i].z, ends[j].x, ends[j].z) < 3f && Touch(ends[i].y0, ends[i].y1, ends[j].y0, ends[j].y1))
					parent[find(ends[j].node)] = find(ends[i].node);
		for(int k = 0; k < roadEdges.Count; k++)
		{
			int from = find(roadEdges[k][0]), to = find(roadEdges[k][1]);
			List<float[]> line = roadLines[roadEdges[k][2]];
			float len = Length(line);
			nodes[from].edges.Add(new Edge { to = to, cost = len, line = line });
			List<float[]> back = new List<float[]>(line); back.Reverse();
			nodes[to].edges.Add(new Edge { to = from, cost = len, line = back });
		}
		foreach(End en in ends) en.node = find(en.node);
		HashSet<int> stemNodes = new HashSet<int>();
		foreach(int[] st in stems)
		{
			Node stem = nodes[find(st[0])];
			if(stem.forks == null) stem.forks = new List<int[]>();
			stem.forks.Add(new[] { find(st[1]), find(st[2]) });
			stemNodes.Add(find(st[0]));
		}
		roles = roles.Select(r => new KeyValuePair<string, int>(r.Key, find(r.Value))).ToList();

		// Surface cells join the cells beside them, the walls stacked on them, and the road
		// ends that run onto them.
		foreach(int n in cells.Values)
		{
			Node c = nodes[n];
			int cx = Cell(c.x), cz = Cell(c.z);
			foreach(int[] d in new[] { new[] { 1, 0 }, new[] { 0, 1 } })
				foreach(int o in CellsAt(cellsAt, cx + d[0], cz + d[1]).Where(o => Beside(c, nodes[o])))
					Join(nodes, n, o, TrackBlocks.CellSize * (c.slow + nodes[o].slow) / 2);
			foreach(int[] d in new[] { new[] { 1, 1 }, new[] { 1, -1 } })
				foreach(int o in CellsAt(cellsAt, cx + d[0], cz + d[1]).Where(o => Beside(c, nodes[o])))
					if(CellsAt(cellsAt, cx + d[0], cz).Any(k => Beside(c, nodes[k])) && CellsAt(cellsAt, cx, cz + d[1]).Any(k => Beside(c, nodes[k])))
						Join(nodes, n, o, TrackBlocks.CellSize * (float)Math.Sqrt(2) * (c.slow + nodes[o].slow) / 2);
			foreach(int o in CellsAt(cellsAt, cx, cz).Where(o => o > n && Stacked(c, nodes[o])))
				Join(nodes, n, o, TrackBlocks.LevelHeight * Math.Abs(nodes[o].y0 + nodes[o].y1 - c.y0 - c.y1) / 2f);
		}
		// (Not an end that another road goes on from: the road is the way on there, and a
		// floor in the next cell is under it or over it. D13-Race has dirt under a ramp.)
		// (A fork's stem has its own two branches whether or not a road goes on from it.)
		HashSet<int> goesOn = new HashSet<int>(ends.Select(en => en.node).Where(n => nodes[n].edges.Select(ed => ed.to).Distinct().Count() > (stemNodes.Contains(n) ? 2 : 1)));
		foreach(End en in ends)
		{
			if(goesOn.Contains(en.node)) continue;
			float px = en.x + (float)Math.Cos(en.heading) * 4, pz = en.z + (float)Math.Sin(en.heading) * 4;
			foreach(int o in CellsAt(cellsAt, Cell(px), Cell(pz)).Where(o => Onto(en, nodes[o])))
				Join(nodes, en.node, o, Dist(en.x, en.z, nodes[o].x, nodes[o].z));
		}

		int jumps = AddJumps(nodes, ends, cells.Values.ToList(), cellsAt, roadsOn) + AddWallJumps(nodes, cells.Values.ToList(), cellsAt);
		Dictionary<int, int> ringOf = new Dictionary<int, int>();   // a ring no jump crosses: the node that is its checkpoint, and the ring's own
		foreach(TrackBlocks.Block ring in t.blocks.Where(b => !TrackBlocks.Drivable(b.name) && TrackBlocks.Role(b.name) == "checkpoint"))
		{
			int own;
			bool crossed;
			int at = AddRing(nodes, ring, out own, out crossed);
			roles.Add(new KeyValuePair<string, int>("checkpoint", at));
			if(!crossed) ringOf[at] = own;
		}

		// The search.
		int start = roles.Where(r => r.Key == "start").Select(r => r.Value).DefaultIfEmpty(-1).First();
		List<int> finishes = roles.Where(r => r.Key == "finish").Select(r => r.Value).ToList();
		List<int> cps = roles.Where(r => r.Key == "checkpoint").Select(r => r.Value).Distinct().ToList();
		if(start < 0 || finishes.Count == 0)
		{
			report = "the map has no " + (start < 0 ? "start" : "finish") + " block";
			return null;
		}
		int startBack = -1;
		if(!nodes[start].cell)
		{
			// the car leaves the start the way the block faces: direction 0 toward +z, 1 toward -x, 2 toward -z, 3 toward +x
			int dir = nodes[start].block.dir;
			float fx = new[] { 0f, -1f, 0f, 1f }[dir], fz = new[] { 1f, 0f, -1f, 0f }[dir];
			startBack = nodes[start].edges.Select(ed => ed.to).Distinct()
				.OrderBy(o => (nodes[o].x - nodes[start].x) * fx + (nodes[o].z - nodes[start].z) * fz).First();
		}

		// The record as a guide (see Guide): its order of the checkpoints, and its jump
		// through a ring that it flies through.
		Guide guide = Guide.Of(record);
		int[] order = guide == null ? null : guide.Order(nodes, cps, ringOf);
		List<string> guided = new List<string>();
		HashSet<int> flown = new HashSet<int>();   // the rings the record's jump is the way through
		if(order != null)
			for(int k = 0; k < order.Length; k++)
			{
				int own;
				if(!ringOf.TryGetValue(cps[order[k]], out own) || !guide.FallingAt(guide.cross[k])) continue;
				if(guide.JumpThrough(nodes, own, guide.cross[k])) { jumps++; flown.Add(own); }
				cps[order[k]] = own;
			}

		Dictionary<long, Search> searches = new Dictionary<long, Search>();
		Func<long, Search> run = s => { Search r; if(!searches.TryGetValue(s, out r)) searches[s] = r = Search.From(nodes, s); return r; };
		Dictionary<int, int> cpIndex = new Dictionary<int, int>();
		for(int i = 0; i < cps.Count; i++) cpIndex[cps[i]] = i;
		HashSet<int> finishSet = new HashSet<int>(finishes);
		// From one state, the cheapest way to each arrival at a checkpoint, or at the finish (to = -1).
		Dictionary<long, List<Leg>> legsFrom = new Dictionary<long, List<Leg>>();
		Func<long, List<Leg>> legs = s =>
		{
			List<Leg> l;
			if(legsFrom.TryGetValue(s, out l)) return l;
			l = new List<Leg>();
			foreach(KeyValuePair<long, float> d in run(s).dist)
			{
				int at = Of(d.Key), i;
				if(cpIndex.TryGetValue(at, out i)) l.Add(new Leg { to = i, state = d.Key, cost = d.Value });
				else if(finishSet.Contains(at)) l.Add(new Leg { to = -1, state = d.Key, cost = d.Value });
			}
			return legsFrom[s] = l;
		};

		// The order. Up to MostExact checkpoints, the cheapest of every order, found Held and
		// Karp's way: the cheapest way through each set of checkpoints, ending at each
		// arrival at each one. With more, the nearest by road each time.
		long startState = State(start, startBack);
		List<long> stops = null;           // the states the line reaches each checkpoint at, in order, then the finish
		int reached = 0;                   // for the report: the most checkpoints reached
		Node lastAt = nodes[start];
		HashSet<int> missing = new HashSet<int>(Enumerable.Range(0, cps.Count));
		bool[] byRecord = null;            // with the record's order: the legs the blocks don't join, which are the record's
		if(order != null)
		{
			// The record's order: each leg in turn, the cheapest way to every arrival at its
			// checkpoint. A leg the blocks don't join is the record's own path.
			int n = cps.Count;
			byRecord = new bool[n + 1];
			Dictionary<long, Arrival>[] at = new Dictionary<long, Arrival>[n + 1];
			at[0] = new Dictionary<long, Arrival> { [startState] = new Arrival { cost = 0 } };
			for(int k = 0; k < n; k++)
			{
				at[k + 1] = new Dictionary<long, Arrival>();
				foreach(KeyValuePair<long, Arrival> s in at[k])
					foreach(Leg lg in legs(s.Key).Where(l => l.to == order[k]))
					{
						Arrival had;
						float cost = s.Value.cost + lg.cost;
						if(!at[k + 1].TryGetValue(lg.state, out had) || cost < had.cost) at[k + 1][lg.state] = new Arrival { cost = cost, from = s.Key };
					}
				if(at[k + 1].Count > 0) continue;
				KeyValuePair<long, Arrival> near = at[k].OrderBy(kv => kv.Value.cost).First();
				at[k + 1][State(cps[order[k]], guide.Behind(nodes, cps[order[k]], guide.cross[k]))] = new Arrival { cost = near.Value.cost + Length(guide.Leg(k)), from = near.Key };
				byRecord[k] = true;
			}
			float bestCost = float.MaxValue;
			long last = 0, end = 0;
			foreach(KeyValuePair<long, Arrival> s in at[n])
				foreach(Leg lg in legs(s.Key).Where(l => l.to < 0))
					if(s.Value.cost + lg.cost < bestCost) { bestCost = s.Value.cost + lg.cost; last = s.Key; end = lg.state; }
			if(bestCost == float.MaxValue)
			{
				float[] p = guide.At(guide.cross[n]);
				last = at[n].OrderBy(kv => kv.Value.cost).First().Key;
				end = State(finishes.OrderBy(f => Dist(nodes[f].x, nodes[f].z, p[0], p[2])).First(), -1);
				byRecord[n] = true;
			}
			stops = new List<long> { end };
			for(int k = n; k > 0; k--) { stops.Insert(0, last); last = at[k][last].from; }
			stops.Insert(0, startState);
		}
		else if(cps.Count <= MostExact)
		{
			int full = (1 << cps.Count) - 1;
			Dictionary<long, Arrival>[] best = new Dictionary<long, Arrival>[full + 1];
			best[0] = new Dictionary<long, Arrival> { [startState] = new Arrival { cost = 0, mask = -1 } };
			for(int mask = 0; mask <= full; mask++)
			{
				if(best[mask] == null) continue;
				foreach(KeyValuePair<long, Arrival> s in best[mask])
					foreach(Leg lg in legs(s.Key))
					{
						if(lg.to < 0 || (mask & (1 << lg.to)) != 0) continue;
						int next = mask | (1 << lg.to);
						if(best[next] == null) best[next] = new Dictionary<long, Arrival>();
						Arrival had;
						float cost = s.Value.cost + lg.cost;
						if(!best[next].TryGetValue(lg.state, out had) || cost < had.cost) best[next][lg.state] = new Arrival { cost = cost, from = s.Key, mask = mask };
					}
			}
			float bestCost = float.MaxValue;
			long last = 0, end = 0;
			if(best[full] != null)
				foreach(KeyValuePair<long, Arrival> s in best[full])
					foreach(Leg lg in legs(s.Key).Where(l => l.to < 0))
						if(s.Value.cost + lg.cost < bestCost) { bestCost = s.Value.cost + lg.cost; last = s.Key; end = lg.state; }
			if(bestCost < float.MaxValue)
			{
				stops = new List<long> { end };
				for(int m = full; m > 0; ) { stops.Insert(0, last); Arrival a = best[m][last]; last = a.from; m = a.mask; }
				stops.Insert(0, startState);
			}
			else
			{
				int most = Enumerable.Range(0, full + 1).Where(m => best[m] != null).OrderByDescending(Bits).First();
				reached = Bits(most);
				lastAt = nodes[Of(best[most].OrderBy(kv => kv.Value.cost).First().Key)];
				missing.RemoveWhere(i => (most & (1 << i)) != 0);
			}
		}
		else
		{
			stops = new List<long> { startState };
			while(missing.Count > 0)
			{
				Leg next = legs(stops[stops.Count - 1]).Where(l => l.to >= 0 && missing.Contains(l.to)).OrderBy(l => l.cost).FirstOrDefault();
				if(next == null) break;
				stops.Add(next.state);
				missing.Remove(next.to);
			}
			Leg home = missing.Count > 0 ? null : legs(stops[stops.Count - 1]).Where(l => l.to < 0).OrderBy(l => l.cost).FirstOrDefault();
			if(home != null) stops.Add(home.state);
			else
			{
				reached = cps.Count - missing.Count;
				lastAt = nodes[Of(stops[stops.Count - 1])];
				stops = null;
			}
		}
		if(stops == null)
		{
			string where = "the finish";
			if(missing.Count > 0)
			{
				Node near = missing.Select(i => nodes[cps[i]]).OrderBy(c => Dist(c.x, c.z, lastAt.x, lastAt.z)).First();
				where = string.Format("the checkpoint {0} at cell {1}, {2}, {3}", near.block.name, near.block.x, near.block.y, near.block.z);
			}
			report = string.Format("the blocks don't join from the start through every checkpoint to the finish: after {0} of {1} checkpoint{2}, no way on to {3}",
				reached, cps.Count, cps.Count == 1 ? "" : "s", where);
			return null;
		}

		// Back through the legs to the nodes, then out to each leg's points.
		List<List<float[]>> lines = new List<List<float[]>>();
		int used = 0;
		float[] tip = { nodes[start].x, nodes[start].z };
		for(int k = 1; k < stops.Count; k++)
		{
			List<float[]> leg = new List<float[]> { tip };
			if(byRecord != null && byRecord[k - 1])
			{
				List<float[]> way = guide.Leg(k - 1);
				leg.AddRange(way);
				guided.Add(string.Format(CultureInfo.InvariantCulture, "the {0:0} m to {1}, which the blocks don't join",
					Length(way), k - 1 < cps.Count ? "checkpoint " + k : "the finish"));
			}
			else
			{
				long src = stops[k - 1];
				Search sr = run(src);
				List<long> piece = new List<long>();
				for(long x = stops[k]; x != src; x = sr.prev[x]) piece.Add(x);
				piece.Reverse();
				int prevNode = Of(src);
				foreach(long s in piece)
				{
					int to = Of(s);
					Edge ed = nodes[prevNode].edges.Where(x => x.to == to).OrderBy(x => x.cost).First();
					if(ed.jump) used++;
					if(flown.Contains(to))
						guided.Add(string.Format("its jump through the checkpoint ring at cell {0}, {1}, {2}", nodes[to].block.x, nodes[to].block.y, nodes[to].block.z));
					List<float[]> pts = ed.line ?? new List<float[]> { new[] { nodes[prevNode].x, nodes[prevNode].z }, new[] { nodes[to].x, nodes[to].z } };
					for(int i = 1; i < pts.Count; i++) leg.Add(pts[i]);
					prevNode = to;
				}
			}
			tip = leg[leg.Count - 1];
			lines.Add(leg);
		}

		// Where a leg doubles back on itself and the record doesn't, or leaves the record
		// out of a run's reach, the record's path (see Mend).
		if(order != null)
		{
			List<float[]> before = new List<float[]>();
			for(int k = 0; k < lines.Count; k++)
			{
				float doubled = 0, beyond = 0;
				if(!byRecord[k]) lines[k] = Mend(lines[k], before, guide.Leg(k), ref doubled, ref beyond);
				string to = k < cps.Count ? "checkpoint " + (k + 1) : "the finish";
				if(doubled > 0)
					guided.Add(string.Format(CultureInfo.InvariantCulture, "{0:0} m on the way to {1}, where the map's line doubled back on itself", doubled, to));
				if(beyond > 0)
					guided.Add(string.Format(CultureInfo.InvariantCulture, "{0:0} m on the way to {1}, where the map's line left it further off than a run may stray", beyond, to));
				before.AddRange(Every(lines[k], 2f));
			}
		}

		List<float> xs = new List<float> { nodes[start].x }, zs = new List<float> { nodes[start].z }, marks = new List<float>();
		float length = 0;
		foreach(List<float[]> leg in lines)
		{
			for(int i = 1; i < leg.Count; i++)
			{
				length += Dist(xs[xs.Count - 1], zs[zs.Count - 1], leg[i][0], leg[i][1]);
				xs.Add(leg[i][0]); zs.Add(leg[i][1]);
			}
			marks.Add(length);
		}

		Route raw = new Route(xs, zs, false);
		Route route = Smooth(raw);
		route.checkpoints = marks.Select(mk => mk * route.length / Math.Max(1f, raw.length)).ToList();
		report = string.Format(CultureInfo.InvariantCulture,
			"{0:0} m from the start through {1} checkpoint{2} to the finish, with {3} jump{4} (of {5} the map allows)",
			route.length, cps.Count, cps.Count == 1 ? "" : "s", used, used == 1 ? "" : "s", jumps);
		if(guided.Count > 0) report += "; the record shows the way for " + string.Join(", and for ", guided);
		else if(guide != null && order == null) report += "; the record's checkpoints don't pair off with the map's, so it isn't the line's guide";
		return route;
	}

	// Gaps the map means you to cross (see the top of this file). One link from each open
	// end, to the nearest landing.
	static int AddJumps(List<Node> nodes, List<End> ends, List<int> cellIds, Dictionary<long, List<int>> cellsAt, Dictionary<long, List<int[]>> roadsOn)
	{
		List<End> open = ends.Where(en => nodes[en.node].edges.Select(ed => ed.to).Distinct().Count() == 1).ToList();
		foreach(int n in cellIds)
		{
			Node c = nodes[n];
			if(c.block.name.Contains("Wall") || c.block.name.Contains("Loop")) continue;   // walls and loops are ridden, not launched from
			int cx = Cell(c.x), cz = Cell(c.z);
			foreach(int[] d in new[] { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } })
			{
				if(CellsAt(cellsAt, cx + d[0], cz + d[1]).Any(o => Near(c, nodes[o]))) continue;
				if(c.block.name.StartsWith("Dirt") && RoadAt(roadsOn, cx + d[0], cz + d[1], c.y0 - 1, c.y1 + 1)) continue;   // a road stands there, not open air
				double side = Math.Atan2(d[1], d[0]);
				if(c.edges.Any(ed => !nodes[ed.to].cell && Math.Abs(Math.Atan2(nodes[ed.to].z - c.z, nodes[ed.to].x - c.x) - side) < 0.3)) continue;
				open.Add(new End { node = n, x = c.x + d[0] * 16f, z = c.z + d[1] * 16f, heading = (float)side, y0 = c.y0, y1 = c.y1, block = c.block });
			}
		}
		int links = 0;
		foreach(End a in open)
		{
			bool ramp = a.block.name.Contains("Slope");
			bool ground = (a.block.flags & 0x1000) != 0 && !TrackBlocks.IsSurface(a.block);
			End best = null;
			float bestD = float.MaxValue;
			bool bestGrass = false;
			float bestNeed = 0;
			foreach(End b in open)
			{
				if(b.node == a.node) continue;
				float d = Dist(a.x, a.z, b.x, b.z);
				if(d > JumpReach) continue;
				if(d >= 1 && Turn(Math.Atan2(b.z - a.z, b.x - a.x), a.heading) > Cone) continue;   // ahead
				if(Turn(b.heading, a.heading + Math.PI) > Cone) continue;                          // facing back
				bool grass = ground && (b.block.flags & 0x1000) != 0 && !TrackBlocks.IsSurface(b.block) && d <= 3 * TrackBlocks.CellSize;
				float land = (b.block.name.Contains("Slope") ? b.y1 - 1 : b.y0) * TrackBlocks.LevelHeight;   // a ramp is landed on at its top
				float fall = (ramp ? a.y1 - 1 : a.y0) * TrackBlocks.LevelHeight - land;
				bool ok = ramp ? b.y0 <= a.y1 + 3 : fall >= 0 && d <= TopSpeed * Math.Sqrt(2 * fall / 9.8) + 1;
				if((ok || grass) && d < bestD) { best = b; bestD = d; bestGrass = grass; bestNeed = !ramp && fall > 0 ? (d - 1) / (float)Math.Sqrt(2 * fall / 9.8) : 0; }
			}
			if(best == null) continue;
			bool side = nodes[a.node].cell;
			nodes[a.node].edges.Add(new Edge { to = best.node, cost = bestD * (bestGrass ? OffRoadCost : JumpCost), jump = true,
				hx = side ? (float)Math.Cos(a.heading) : 0, hz = side ? (float)Math.Sin(a.heading) : 0, need = side ? bestNeed : 0 });
			links++;
		}
		return links;
	}

	// --- walls and loops ---------------------------------------------------------------
	//
	// A wall is a platform piece the car rides on its side: the walls, the quarter-pipe at
	// a loop's foot (LoopStart, and LoopRight, which turns as it climbs), and the curve at its
	// top (LoopEnd), driven upside down. The car gets onto a wall from the floor only at the
	// foot of a quarter-pipe. From there it rides up and down the walls stacked on it, along
	// the walls beside it, and over the top of a loop.
	static bool IsWall(string name)
	{
		return name.StartsWith("Loop") || (name.StartsWith("Platform") && (name.Contains("Loop") || name.Contains("Wall")) && !name.Contains("WallBorder"));
	}
	static bool IsQuarterPipe(string name) { return name.StartsWith("Loop") || name.Contains("LoopStart"); }

	// Cells side by side that the car can drive between: floor to floor within two levels
	// (hills), wall to wall within a level, and floor to wall only at a quarter-pipe's foot.
	static bool Beside(Node a, Node b)
	{
		bool wa = IsWall(a.block.name), wb = IsWall(b.block.name);
		if(!wa && !wb) return Near(a, b);
		if(wa && wb) return Touch(a.y0, a.y1, b.y0, b.y1);
		Node w = wa ? a : b, f = wa ? b : a;
		return IsQuarterPipe(w.block.name) && Touch(w.y0, w.y0, f.y0, f.y1);
	}

	// Walls stacked in one column, with at most a level missing between them.
	static bool Stacked(Node a, Node b)
	{
		return IsWall(a.block.name) && IsWall(b.block.name) && a.y0 <= b.y1 + 1 && b.y0 <= a.y1 + 1;
	}

	// A wall with nothing stacked on it.
	static bool Top(List<Node> nodes, Dictionary<long, List<int>> cellsAt, int n)
	{
		Node a = nodes[n];
		return !CellsAt(cellsAt, Cell(a.x), Cell(a.z)).Any(o => o != n && nodes[o].y0 >= a.y0 && Stacked(a, nodes[o]));
	}

	// A road end runs onto a floor cell at its level, or onto a quarter-pipe's foot.
	static bool Onto(End en, Node c)
	{
		if(!IsWall(c.block.name)) return Touch(en.y0, en.y1, c.y0, c.y1);
		return IsQuarterPipe(c.block.name) && Touch(en.y0, en.y1, c.y0, c.y0);
	}

	// Two ways across open air between walls. The top of a loop can be open for a cell,
	// which the car crosses upside down from the curve to the wall it faces (D12-Speed has
	// two). And a wall jump: off the top of a straight wall and along its line, to the top
	// of the next straight wall that faces the same way (C03-Acrobatic's is 160 m). Not off
	// a quarter-pipe alone: D12-Speed's run falls through the gap in its half-pipe.
	static int AddWallJumps(List<Node> nodes, List<int> cellIds, Dictionary<long, List<int>> cellsAt)
	{
		HashSet<long> pairs = new HashSet<long>();
		Action<int, int, float> leap = (a, b, d) =>
		{
			if(!pairs.Add((long)Math.Min(a, b) * 1000003L + Math.Max(a, b))) return;
			nodes[a].edges.Add(new Edge { to = b, cost = d * JumpCost, jump = true });
			nodes[b].edges.Add(new Edge { to = a, cost = d * JumpCost, jump = true });
		};
		foreach(int n in cellIds)
		{
			Node a = nodes[n];
			if(!IsWall(a.block.name)) continue;
			int cx = Cell(a.x), cz = Cell(a.z), dir = a.block.dir;
			int fx = new[] { 0, -1, 0, 1 }[dir], fz = new[] { 1, 0, -1, 0 }[dir];   // which way it faces, as for the start
			if(!Top(nodes, cellsAt, n)) continue;
			if(a.block.name.Contains("LoopEnd") && !CellsAt(cellsAt, cx + fx, cz + fz).Any(o => Touch(a.y0, a.y1, nodes[o].y0, nodes[o].y1)))
				foreach(int o in CellsAt(cellsAt, cx + 2 * fx, cz + 2 * fz).Where(o => IsWall(nodes[o].block.name) && Top(nodes, cellsAt, o) && Touch(a.y0, a.y1, nodes[o].y0, nodes[o].y1)))
					leap(n, o, 2 * TrackBlocks.CellSize);
			if(IsQuarterPipe(a.block.name)) continue;   // a wall jump leaves a wall's straight side, not a quarter-pipe
			foreach(int side in new[] { 1, -1 })
			{
				int px = -fz * side, pz = fx * side;   // along the wall
				for(int k = 1; k * TrackBlocks.CellSize <= JumpReach; k++)
				{
					List<int> there = CellsAt(cellsAt, cx + k * px, cz + k * pz).Where(o => Touch(a.y0, a.y1 + 2, nodes[o].y0, nodes[o].y1)).ToList();
					if(there.Count == 0) continue;
					int land = there.Where(o => k > 1 && IsWall(nodes[o].block.name) && !IsQuarterPipe(nodes[o].block.name) && nodes[o].block.dir == dir
						&& Math.Abs(nodes[o].y1 - a.y1) <= 2 && Top(nodes, cellsAt, o)).DefaultIfEmpty(-1).First();
					if(land >= 0) leap(n, land, k * TrackBlocks.CellSize);
					break;   // the first thing along the line ends the jump, landing or not
				}
			}
		}
		return pairs.Count;
	}

	// A checkpoint ring hangs in the air (CheckpointRingV on A01-Race) and is passed by
	// jumping through it: each jump that crosses the ring's cell, within two levels of it,
	// can go through the ring on its way. A ring that no jump crosses hangs over the road
	// (D13-Race has one), and passing it is driving under it: its checkpoint is the point
	// of road or floor in its cell nearest the ring.
	// (With a record that flies through such a ring, the record's jump is the way through
	// it instead: see Guide.) own is the ring's own node, and crossed whether a jump crosses it.
	static int AddRing(List<Node> nodes, TrackBlocks.Block ring, out int own, out bool crossed)
	{
		int x0, z0, x1, z1, y0, y1;
		TrackBlocks.Footprint(ring, out x0, out z0, out x1, out z1, out y0, out y1);
		int id = nodes.Count;
		own = id;
		Node r = new Node { x = (x0 + x1) * TrackBlocks.CellSize / 2, z = (z0 + z1) * TrackBlocks.CellSize / 2, y0 = y0, y1 = y1, block = ring };
		nodes.Add(r);
		crossed = false;
		for(int u = 0; u < id; u++)
			foreach(Edge ed in nodes[u].edges.Where(e => e.jump).ToList())
			{
				Node a = nodes[u], b = nodes[ed.to];
				if(Math.Min(a.y0, b.y0) > y1 + 2 || Math.Max(a.y1, b.y1) < y0 - 2) continue;
				float len = Dist(a.x, a.z, b.x, b.z);
				bool through = false;
				for(float f = 0; f <= 1 && !through; f += 1f / Math.Max(1f, len))
				{
					float px = a.x + (b.x - a.x) * f, pz = a.z + (b.z - a.z) * f;
					through = px >= x0 * TrackBlocks.CellSize && px < x1 * TrackBlocks.CellSize && pz >= z0 * TrackBlocks.CellSize && pz < z1 * TrackBlocks.CellSize;
				}
				if(!through) continue;
				float per = ed.cost / Math.Max(1f, len);
				a.edges.Add(new Edge { to = id, cost = Dist(a.x, a.z, r.x, r.z) * per, jump = true, hx = ed.hx, hz = ed.hz, need = ed.need });
				r.edges.Add(new Edge { to = ed.to, cost = Dist(r.x, r.z, b.x, b.z) * per, jump = true });
				crossed = true;
			}
		if(crossed) return id;
		int under = Enumerable.Range(0, id)
			.Where(u => nodes[u].edges.Count > 0 && Cell(nodes[u].x) >= x0 && Cell(nodes[u].x) < x1 && Cell(nodes[u].z) >= z0 && Cell(nodes[u].z) < z1
				&& nodes[u].y0 <= y1 + 2 && y0 <= nodes[u].y1 + 2)
			.OrderBy(u => Dist(nodes[u].x, nodes[u].z, r.x, r.z)).DefaultIfEmpty(id).First();
		return under;
	}

	// --- the record as a guide ---------------------------------------------------------
	//
	// Where the blocks can't say which way the line goes, the track's record shows it, for
	// that stretch and no further:
	//   the checkpoints are taken in the record's order: a map leaves the order open, and
	//     the blocks only say which order is shortest;
	//   a checkpoint ring that the record flies through isn't driven under: the record's
	//     jump is the way through it, from the last road or floor the record was on before
	//     the ring to the first it comes down on (D13-Race's last ring hangs 25 m up);
	//   a leg, from one checkpoint to the next, that the blocks don't join is the record's;
	//   and where the line doubles back on itself (it turns round and drives back the way
	//     it came, to get round a way the blocks don't show it) and the record doesn't, or
	//     the line's own way leaves the record further off than a run may stray from its
	//     line (so no run on it could ever take the record's way), the line takes the
	//     record's path from where the two part to where they meet again (see Mend).
	// The record is used only if its checkpoints pair off with the map's, one to one.
	class Guide
	{
		public readonly List<float> t, x, y, z;
		public readonly List<float> cross;   // seconds: each checkpoint in the order the record took them, then the finish

		Guide(WorldRecord r) { t = r.t; x = r.x; y = r.y; z = r.z; cross = r.checkpoints; }
		public static Guide Of(WorldRecord r) { return r != null && r.t.Count > 4 && r.checkpoints.Count > 0 ? new Guide(r) : null; }

		// The first sample at or after a time.
		public int After(float time)
		{
			int i = 0;
			while(i < t.Count - 1 && t[i] < time) i++;
			return i;
		}

		// Where the car was at a time: x, y (up), z.
		public float[] At(float time)
		{
			int i = Math.Max(1, After(time));
			float f = Math.Max(0f, Math.Min(1f, (time - t[i - 1]) / Math.Max(1e-6f, t[i] - t[i - 1])));
			return new[] { x[i - 1] + (x[i] - x[i - 1]) * f, y[i - 1] + (y[i] - y[i - 1]) * f, z[i - 1] + (z[i] - z[i - 1]) * f };
		}

		// The path over the ground from one time to another.
		public List<float[]> Path(float from, float to)
		{
			float[] a = At(from), b = At(to);
			List<float[]> p = new List<float[]> { new[] { a[0], a[2] } };
			for(int i = 0; i < t.Count; i++)
				if(t[i] > from && t[i] < to) p.Add(new[] { x[i], z[i] });
			p.Add(new[] { b[0], b[2] });
			return p;
		}

		// The record's leg to its k-th crossing (the last is the finish), from the one before, or the start.
		public List<float[]> Leg(int k) { return Path(k == 0 ? t[0] : cross[k - 1], cross[k]); }

		// In the air the car falls at 25 m/s2, which shows in how its height changes from
		// sample to sample; on a road or a floor, hills and all, that stays near nothing.
		public bool Falling(int i)
		{
			if(i < 1 || i > t.Count - 2) return false;
			float h = (t[i + 1] - t[i - 1]) / 2;
			return h > 0 && (y[i + 1] - 2 * y[i] + y[i - 1]) / (h * h) < -20f;
		}
		public bool FallingAt(float time) { int i = After(time); return Falling(i) && Falling(i - 1); }

		// The order the record took the checkpoints in: each crossing is the nearest
		// checkpoint not yet taken, within a cell and a half of it. Null if they don't pair
		// off, one to one.
		public int[] Order(List<Node> nodes, List<int> cps, Dictionary<int, int> ringOf)
		{
			if(cross.Count - 1 != cps.Count) return null;
			int[] order = new int[cps.Count];
			bool[] taken = new bool[cps.Count];
			for(int k = 0; k < order.Length; k++)
			{
				float[] p = At(cross[k]);
				int best = -1;
				float bestD = 1.5f * TrackBlocks.CellSize;
				for(int i = 0; i < cps.Count; i++)
				{
					int own;
					Node n = nodes[ringOf.TryGetValue(cps[i], out own) ? own : cps[i]];
					float d = Dist(n.x, n.z, p[0], p[2]);
					if(!taken[i] && d < bestD) { best = i; bestD = d; }
				}
				if(best < 0) return null;
				taken[best] = true;
				order[k] = best;
			}
			return order;
		}

		// The road or floor the car is on at a sample: the nearest node of a block at the
		// car's height (as TrackBlocks.Check takes it), a road's end or middle within 12 m,
		// or the floor cell the car is over. -1 if there is none: the car is in the air, or
		// on something the blocks don't model.
		public int On(List<Node> nodes, int count, int i)
		{
			int level = (int)Math.Floor((y[i] - 1f) / TrackBlocks.LevelHeight), best = -1;
			float bestD = float.MaxValue;
			for(int u = 0; u < count; u++)
			{
				Node n = nodes[u];
				if(n.edges.Count == 0 || level < n.y0 || level > n.y1 || !TrackBlocks.Drivable(n.block.name) || IsWall(n.block.name)) continue;
				float d = Dist(n.x, n.z, x[i], z[i]);
				if((n.cell ? Cell(n.x) == Cell(x[i]) && Cell(n.z) == Cell(z[i]) : d <= 12f) && d < bestD) { best = u; bestD = d; }
			}
			return best;
		}

		// The record's jump through a ring, as two links: from the road or floor it left to
		// the ring, where it crossed it, and from there to where it came down. An end the
		// blocks don't model gets no link, and the leg that then has no way is the record's.
		// Whether the link to the ring was made.
		public bool JumpThrough(List<Node> nodes, int ring, float time)
		{
			float[] p = At(time);
			Node r = nodes[ring];
			r.x = p[0]; r.z = p[2];
			int i = After(time), off = i - 1, down = i;
			while(off > 0 && Falling(off)) off--;
			while(down < t.Count - 1 && Falling(down)) down++;
			int from = -1, to = -1;
			for(int k = off; k >= Math.Max(0, off - 5) && from < 0; k--)
				if((from = On(nodes, ring, k)) >= 0) off = k;
			for(int k = down + 1; k <= Math.Min(t.Count - 1, down + 6) && to < 0; k++)
				if((to = On(nodes, ring, k)) >= 0) down = k;
			if(from >= 0)
			{
				List<float[]> line = new List<float[]> { new[] { nodes[from].x, nodes[from].z } };
				for(int k = off + 1; k < i; k++) line.Add(new[] { x[k], z[k] });
				line.Add(new[] { r.x, r.z });
				// taken as fast as the record took it: so, if that is faster than a car comes out of a turn, only going straight at it
				int o0 = Math.Max(0, off - 1), o1 = Math.Min(t.Count - 1, off + 1);
				float run = Dist(x[o0], z[o0], x[o1], z[o1]);
				nodes[from].edges.Add(new Edge { to = ring, cost = Length(line) * JumpCost, line = line, jump = true,
					hx = (x[o1] - x[o0]) / Math.Max(1e-3f, run), hz = (z[o1] - z[o0]) / Math.Max(1e-3f, run), need = run / Math.Max(1e-3f, t[o1] - t[o0]) });
			}
			if(to >= 0)
			{
				List<float[]> line = new List<float[]> { new[] { r.x, r.z } };
				for(int k = i; k <= down; k++) line.Add(new[] { x[k], z[k] });
				r.edges.Add(new Edge { to = to, cost = Length(line) * JumpCost, line = line });   // the same jump: counted once
			}
			return from >= 0;
		}

		// Arriving at a node by the record's path: the node beside it that is most behind the
		// car, which the line may not go back to (-1 if none is behind).
		public int Behind(List<Node> nodes, int at, float time)
		{
			float[] a = At(time - 0.2f), b = At(time + 0.2f);
			float hx = b[0] - a[0], hz = b[2] - a[2], least = 0;
			int behind = -1;
			foreach(int o in nodes[at].edges.Select(e => e.to).Distinct())
			{
				float dot = (nodes[o].x - nodes[at].x) * hx + (nodes[o].z - nodes[at].z) * hz;
				if(dot < least) { behind = o; least = dot; }
			}
			return behind;
		}
	}

	const float Together = 20f;      // meters: a point of the line this near the record, heading its way, is with it
	const float DoublesBack = 20f;   // meters of a stretch that run back along the line's earlier path, for it to be doubling back
	const float OutOfReach = GameTrainer.MaxOffRoute - 15f;   // meters from the line at which the record counts as out of a run's reach

	// A leg of the line is walked beside the record's same leg. A point of the line is with
	// the record where the record, no earlier than at the last such point, passes within
	// Together meters of it heading within 60 degrees of the same way. A stretch between
	// two such points has left the record's way, which is the line's business on open
	// floor, where the map's shortest way and a fast car's differ. The record's path
	// replaces the stretch in two cases only:
	//   the line doubles back in it: it runs back along the way it came (within 6 m of an
	//     earlier point of itself, heading the other way), so the blocks have sent it back
	//     down a road it had already driven where the record went on;
	//   or the record, somewhere in it, is further from the stretch than a run may stray
	//     from its line, less 15 m: a run that keeps to this line could never take the
	//     record's way there (D13-Race's record swings 99 m wide of the shortest way
	//     across its dirt).
	// The record's path is joined in where the two are nearest within 40 m before the
	// stretch and after it. doubled and beyond are how much of the record went in for each.
	static List<float[]> Mend(List<float[]> leg, List<float[]> before, List<float[]> record, ref float doubled, ref float beyond)
	{
		List<float[]> L = Every(leg, 2f), R = Every(record, 2f);
		if(L.Count < 3 || R.Count < 3) return leg;
		int[] partner = new int[L.Count];
		for(int i = 1, j0 = 0; i < L.Count; i++)
		{
			partner[i] = -1;
			double h = Heading(L, i);
			float bestD = Together;
			for(int j = j0; j < R.Count; j++)
			{
				float d = Dist(L[i][0], L[i][1], R[j][0], R[j][1]);
				if(d < bestD && Turn(h, Heading(R, j)) <= Math.PI / 3) { partner[i] = j; bestD = d; }
			}
			if(partner[i] >= 0) j0 = partner[i];
		}
		partner[L.Count - 1] = R.Count - 1;
		Func<int, float> gap = q => Dist(L[q][0], L[q][1], R[partner[q]][0], R[partner[q]][1]);

		List<float[]> made = null;   // the leg with the record's path in it, once there is a stretch to replace
		int kept = 0;                // the leg's points before this one are in it
		for(int i = 1; i < L.Count; i++)
		{
			if(partner[i] >= 0) continue;
			int i1 = i - 1;
			while(partner[i] < 0) i++;
			int i2 = i, back = 0;
			for(int q = i1 + 1; q < i2; q++)
				if(RunsBack(L, q, before)) back++;
			bool far = false;
			for(int j = partner[i1] + 1; j < partner[i2] && !far; j++)
			{
				float least = float.MaxValue;
				for(int q = i1; q <= i2; q++) least = Math.Min(least, Dist(L[q][0], L[q][1], R[j][0], R[j][1]));
				far = least > OutOfReach;
			}
			if(back * 2f < DoublesBack && !far) continue;
			int a = i1, b = i2;
			for(int q = i1; q >= Math.Max(kept, i1 - 20) && partner[q] >= 0; q--)
				if(gap(q) < gap(a)) a = q;
			for(int q = i2; q <= Math.Min(L.Count - 1, i2 + 20) && partner[q] >= 0; q++)
				if(gap(q) < gap(b)) b = q;
			if(made == null) made = new List<float[]>();
			for(int q = kept; q <= a; q++) made.Add(L[q]);
			for(int j = partner[a] + 1; j < partner[b]; j++) made.Add(R[j]);
			if(back * 2f >= DoublesBack) doubled += 2f * (partner[b] - partner[a]);
			else beyond += 2f * (partner[b] - partner[a]);
			kept = b;
			i = b;
		}
		if(made == null) return leg;
		for(int q = kept; q < L.Count; q++) made.Add(L[q]);
		return made;
	}

	// Whether the line at point q of a leg runs back along its own earlier path: an earlier
	// point (of the legs before, or 30 m or more back in this one) within 6 m, heading
	// the other way.
	static bool RunsBack(List<float[]> leg, int q, List<float[]> before)
	{
		double h = Heading(leg, q);
		for(int e = 0; e < before.Count; e++)
			if(Dist(leg[q][0], leg[q][1], before[e][0], before[e][1]) < 6f && Turn(h, Heading(before, e)) > 150 * Math.PI / 180) return true;
		for(int e = 0; e < q - 15; e++)
			if(Dist(leg[q][0], leg[q][1], leg[e][0], leg[e][1]) < 6f && Turn(h, Heading(leg, e)) > 150 * Math.PI / 180) return true;
		return false;
	}

	// A path's points every step meters along it, from its first.
	static List<float[]> Every(List<float[]> path, float step)
	{
		List<float[]> o = new List<float[]> { path[0] };
		float carry = 0;
		for(int i = 1; i < path.Count; i++)
		{
			float[] a = path[i - 1], b = path[i];
			float d = Dist(a[0], a[1], b[0], b[1]);
			if(d <= 0) continue;
			for(float s = step - carry; s <= d; s += step) o.Add(new[] { a[0] + (b[0] - a[0]) * s / d, a[1] + (b[1] - a[1]) * s / d });
			carry = (carry + d) % step;
		}
		return o;
	}

	// Which way a path heads at a point: from two points back to two on.
	static double Heading(List<float[]> p, int i)
	{
		float[] a = p[Math.Max(0, i - 2)], b = p[Math.Min(p.Count - 1, i + 2)];
		return Math.Atan2(b[1] - a[1], b[0] - a[0]);
	}

	// Shortest ways from one state (a node, and the node the car came from) to every other,
	// never going straight back to the node it came from.
	class Search
	{
		public Dictionary<long, float> dist = new Dictionary<long, float>();
		public Dictionary<long, long> prev = new Dictionary<long, long>();

		public static Search From(List<Node> nodes, long src)
		{
			Search s = new Search();
			s.dist[src] = 0;
			SortedSet<Tuple<float, long>> queue = new SortedSet<Tuple<float, long>> { Tuple.Create(0f, src) };
			while(queue.Count > 0)
			{
				Tuple<float, long> top = queue.Min;
				queue.Remove(top);
				int u = Of(top.Item2), back = Back(top.Item2);
				foreach(Edge ed in nodes[u].edges)
				{
					if(ed.to == back) continue;
					if(nodes[u].forks != null && nodes[u].forks.Any(f => (f[0] == back && f[1] == ed.to) || (f[1] == back && f[0] == ed.to))) continue;
					if(ed.need > TurnSpeed && back >= 0)
					{
						// off the side of a floor faster than a car comes out of a turn: only going straight
						// at it (within 45 degrees), not off a turn on the spot or down a wall
						float vx = nodes[u].x - nodes[back].x, vz = nodes[u].z - nodes[back].z;
						if(IsWall(nodes[back].block.name) || vx * ed.hx + vz * ed.hz < 0.7f * (float)Math.Sqrt(vx * vx + vz * vz)) continue;
					}
					long ns = State(ed.to, u);
					float nd = top.Item1 + ed.cost, had;
					if(s.dist.TryGetValue(ns, out had))
					{
						if(nd >= had) continue;
						queue.Remove(Tuple.Create(had, ns));
					}
					s.dist[ns] = nd;
					s.prev[ns] = top.Item2;
					queue.Add(Tuple.Create(nd, ns));
				}
			}
			return s;
		}
	}

	class Arrival { public float cost; public long from; public int mask; }   // mask: the checkpoints passed before
	class Leg { public int to; public long state; public float cost; }        // to: a checkpoint's index, or -1 for the finish

	static long State(int node, int back) { return (long)node * 1000003L + (back + 1); }
	static int Of(long state) { return (int)(state / 1000003L); }
	static int Back(long state) { return (int)(state % 1000003L) - 1; }

	// A point every 2 m, each the average of the points within 10 m of it, so steps across
	// open floor become curves. Roads' own curves hardly move: a one-cell corner by under 2 m.
	static Route Smooth(Route r)
	{
		List<float> px = new List<float>(), pz = new List<float>();
		for(float s = 0; s < r.length; s += 2f) { float x, z; r.PointAt(s, out x, out z); px.Add(x); pz.Add(z); }
		float ex, ez; r.PointAt(r.length, out ex, out ez); px.Add(ex); pz.Add(ez);
		List<float> sx = new List<float>(), sz = new List<float>();
		for(int i = 0; i < px.Count; i++)
		{
			int k = Math.Min(5, Math.Min(i, px.Count - 1 - i));
			float ax = 0, az = 0;
			for(int j = i - k; j <= i + k; j++) { ax += px[j]; az += pz[j]; }
			sx.Add(ax / (2 * k + 1)); sz.Add(az / (2 * k + 1));
		}
		return new Route(sx, sz, false);
	}

	static void Join(List<Node> nodes, int a, int b, float cost)
	{
		nodes[a].edges.Add(new Edge { to = b, cost = cost });
		nodes[b].edges.Add(new Edge { to = a, cost = cost });
	}

	// Whether a road stands in a cell's column, within a level of levels y0 to y1.
	static bool RoadAt(Dictionary<long, List<int[]>> roadsOn, int x, int z, int y0, int y1)
	{
		List<int[]> there;
		return roadsOn.TryGetValue(Key(x, 0, z), out there) && there.Any(r => Touch(r[0], r[1], y0, y1));
	}

	static IEnumerable<int> CellsAt(Dictionary<long, List<int>> cellsAt, int x, int z)
	{
		List<int> l;
		return cellsAt.TryGetValue(Key(x, 0, z), out l) ? l : Enumerable.Empty<int>();
	}

	static bool Touch(int a0, int a1, int b0, int b1) { return a0 <= b1 && b0 <= a1; }                         // within a level
	static bool Near(Node a, Node b) { return a.y0 <= b.y1 + 1 && b.y0 <= a.y1 + 1; }                         // within two (hills)
	static int Bits(int m) { int k = 0; for(; m != 0; m &= m - 1) k++; return k; }
	static int Cell(float m) { return (int)Math.Floor(m / TrackBlocks.CellSize); }
	static long Key(int x, int y, int z) { return ((long)(x + 1000) * 4096 + (y + 1000)) * 4096 + (z + 1000); }
	static float Dist(float ax, float az, float bx, float bz) { return (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az)); }
	static float Length(List<float[]> l) { float s = 0; for(int i = 1; i < l.Count; i++) s += Dist(l[i - 1][0], l[i - 1][1], l[i][0], l[i][1]); return s; }
	static double Turn(double a, double b) { return Math.Abs(((a - b + Math.PI) % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI) - Math.PI); }
}
