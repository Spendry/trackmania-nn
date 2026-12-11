using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

// The racing line: a polyline the car follows. In the sim it is the track's centerline.
// In Trackmania it is recorded from one drive by a human (x and z, in meters).
public class Route
{
	public readonly float[] xs, ys;
	public readonly float[] cum;     // distance along the route at each point
	public readonly float[] segLen;  // length of segment i -> i+1
	public readonly float length;
	public readonly bool closed;     // a loop (sim) or start-to-finish (Trackmania)
	public List<float> checkpoints = new List<float>();   // distance along the route of each checkpoint
	public float lapTime;            // seconds the drive that made this line took (0 = unknown)

	public int Count { get { return xs.Length; } }
	private int SegCount { get { return closed ? xs.Length : xs.Length - 1; } }

	public Route(IList<float> xs, IList<float> ys, bool closed)
	{
		this.xs = xs.ToArray();
		this.ys = ys.ToArray();
		this.closed = closed;
		int n = this.xs.Length;
		cum = new float[n];
		segLen = new float[n];
		for(int i = 0; i < SegCount; i++)
		{
			int j = (i + 1) % n;
			segLen[i] = Dist(this.xs[i], this.ys[i], this.xs[j], this.ys[j]);
			cum[i] = length;
			length += segLen[i];
		}
		if(!closed) cum[n - 1] = length;
	}

	public static float Dist(float ax, float ay, float bx, float by)
	{
		float dx = bx - ax, dy = by - ay;
		return (float)Math.Sqrt(dx * dx + dy * dy);
	}

	private int Wrap(int i)
	{
		int n = SegCount;
		return ((i % n) + n) % n;
	}

	// Closest point on the route to (px, py). segIndex is where to search from
	// (pass -1 to search the whole route, e.g. after a respawn).
	// Returns the distance along the route; also gives that point.
	public float Locate(float px, float py, ref int segIndex, out float qx, out float qy)
	{
		float bestD2 = float.MaxValue, bestT = 0;
		int bestJ = 0;
		int from, to;
		if(segIndex < 0) { from = 0; to = SegCount - 1; }
		else { from = segIndex - 4; to = segIndex + 6; }

		for(int k = from; k <= to; k++)
		{
			int j;
			if(closed) j = Wrap(k);
			else if(k < 0 || k >= SegCount) continue;
			else j = k;

			int j1 = (j + 1) % xs.Length;
			float ax = xs[j], ay = ys[j];
			float abx = xs[j1] - ax, aby = ys[j1] - ay;
			float len2 = abx * abx + aby * aby;
			float t = len2 > 0 ? ((px - ax) * abx + (py - ay) * aby) / len2 : 0;
			t = Math.Max(0, Math.Min(1, t));
			float cx = ax + t * abx - px, cy = ay + t * aby - py;
			float d2 = cx * cx + cy * cy;
			if(d2 < bestD2)
			{
				bestD2 = d2;
				bestJ = j;
				bestT = t;
			}
		}
		segIndex = bestJ;
		int b = (bestJ + 1) % xs.Length;
		qx = xs[bestJ] + bestT * (xs[b] - xs[bestJ]);
		qy = ys[bestJ] + bestT * (ys[b] - ys[bestJ]);
		return cum[bestJ] + bestT * segLen[bestJ];
	}

	// Locate, for something that can leave this line and join it again further on: a
	// record on a route its driver cut across, or a car on a route that goes the long
	// way round the record's line. Locate only looks beside the last place, so after
	// a cut it would stay where the two parted, for the rest of the run.
	//
	// Here, once the nearest point beside the last place is more than Lost away, the
	// next Reach meters of the line are searched for the first place that comes within
	// Found and runs the way the thing is heading (hx, hy), within 60 degrees. A corner
	// that brings the line back near itself runs the other way, so it isn't taken for a
	// cut, and a part of the track that the line comes through a second time, much
	// later, is out of reach. The search then carries on from there, and rejoined says so.
	public const float Lost = 20f;    // meters from the line beside the last place: it may have left it
	public const float Found = 12f;   // meters from a later part of the line: it has joined it again
	public const float Reach = 400f;  // meters of line a cut can skip
	public float LocateRejoining(float px, float py, float hx, float hy, ref int segIndex, out float qx, out float qy, out bool rejoined)
	{
		rejoined = false;
		float s = Locate(px, py, ref segIndex, out qx, out qy);
		float away = Dist(px, py, qx, qy);
		float heading = (float)Math.Sqrt(hx * hx + hy * hy);
		if(closed || away <= Lost || heading < 1e-6f) return s;

		// nearer than Found, and less than half as far as the line it was on
		float bestD2 = Math.Min(Found * Found, away * away / 4f), bestT = 0;
		int bestJ = -1;
		for(int j = segIndex + 7; j < SegCount && cum[j] <= s + Reach; j++)
		{
			if(bestJ >= 0 && j > bestJ + 15) break;   // the first such place, not one further on
			float ax = xs[j], ay = ys[j];
			float abx = xs[j + 1] - ax, aby = ys[j + 1] - ay;
			float len2 = abx * abx + aby * aby;
			if(len2 <= 0 || abx * hx + aby * hy < 0.5f * (float)Math.Sqrt(len2) * heading) continue;
			float t = Math.Max(0, Math.Min(1, ((px - ax) * abx + (py - ay) * aby) / len2));
			float cx = ax + t * abx - px, cy = ay + t * aby - py;
			float d2 = cx * cx + cy * cy;
			if(d2 < bestD2)
			{
				bestD2 = d2;
				bestJ = j;
				bestT = t;
			}
		}
		if(bestJ < 0) return s;

		rejoined = true;
		segIndex = bestJ;
		qx = xs[bestJ] + bestT * (xs[bestJ + 1] - xs[bestJ]);
		qy = ys[bestJ] + bestT * (ys[bestJ + 1] - ys[bestJ]);
		return cum[bestJ] + bestT * segLen[bestJ];
	}

	// The point s along the route. Loops wrap around; open routes stop at the finish.
	public void PointAt(float s, out float px, out float py)
	{
		if(closed) s = ((s % length) + length) % length;
		else s = Math.Max(0, Math.Min(length, s));

		// binary search for the segment containing s
		int lo = 0, hi = SegCount - 1;
		while(lo < hi)
		{
			int mid = (lo + hi + 1) / 2;
			if(cum[mid] <= s) lo = mid; else hi = mid - 1;
		}
		int j1 = (lo + 1) % xs.Length;
		float t = segLen[lo] > 0 ? (s - cum[lo]) / segLen[lo] : 0;
		t = Math.Max(0, Math.Min(1, t));
		px = xs[lo] + t * (xs[j1] - xs[lo]);
		py = ys[lo] + t * (ys[j1] - ys[lo]);
	}

	// File format: one "x z" pair per line, in meters, then "cp <distance>" per checkpoint,
	// then "time <seconds>" for the drive that made the line, if known.
	public void Save(string path)
	{
		CultureInfo inv = CultureInfo.InvariantCulture;
		File.WriteAllLines(path, Enumerable.Range(0, Count)
			.Select(i => xs[i].ToString("0.###", inv) + " " + ys[i].ToString("0.###", inv))
			.Concat(checkpoints.Select(c => "cp " + c.ToString("0.#", inv)))
			.Concat(lapTime > 0 ? new[] { "time " + lapTime.ToString("0.###", inv) } : new string[0]));
	}

	// A line from a drive: a point every 2 m of the path, and a checkpoint wherever the
	// checkpoint count went up (the finish counts as the last checkpoint).
	public static Route FromDrive(IList<float> x, IList<float> z, IList<int> checkpointCount, float lapTime)
	{
		List<float> xs = new List<float>(), zs = new List<float>(), cps = new List<float>();
		float length = 0;
		int lastCp = checkpointCount.Count > 0 ? checkpointCount[0] : 0;
		for(int i = 0; i < x.Count; i++)
		{
			bool last = i == x.Count - 1;
			if(xs.Count == 0 || last || Dist(xs[xs.Count - 1], zs[zs.Count - 1], x[i], z[i]) >= 2f)
			{
				if(xs.Count > 0) length += Dist(xs[xs.Count - 1], zs[zs.Count - 1], x[i], z[i]);
				xs.Add(x[i]);
				zs.Add(z[i]);
			}
			if(checkpointCount[i] > lastCp)
			{
				cps.Add(length);
				lastCp = checkpointCount[i];
			}
		}
		Route r = new Route(xs, zs, false);
		r.checkpoints = cps;
		r.lapTime = lapTime;
		return r;
	}

	public static Route Load(string path)
	{
		List<float> x = new List<float>(), y = new List<float>(), cps = new List<float>();
		float time = 0;
		foreach(string line in File.ReadAllLines(path))
		{
			string[] parts = line.Split(new[]{' '}, StringSplitOptions.RemoveEmptyEntries);
			if(parts.Length < 2) continue;
			if(parts[0] == "cp")
			{
				cps.Add(float.Parse(parts[1], CultureInfo.InvariantCulture));
				continue;
			}
			if(parts[0] == "time")
			{
				time = float.Parse(parts[1], CultureInfo.InvariantCulture);
				continue;
			}
			x.Add(float.Parse(parts[0], CultureInfo.InvariantCulture));
			y.Add(float.Parse(parts[1], CultureInfo.InvariantCulture));
		}
		Route r = new Route(x, y, false);
		r.checkpoints = cps;
		r.lapTime = time;
		return r;
	}
}

// What the brain sees. The sim and the real game both call this, so a brain
// trained in the sim reads the game the same way.
public static class Sensors
{
	// Points on the racing line this many meters ahead of the car.
	public static readonly float[] LookAhead = { 10f, 25f, 50f, 80f, 120f };
	// Seconds back for the "speed now versus then" inputs.
	public static readonly float[] Lags = { 1f, 2f, 4f, 8f };
	// The first 9 inputs see the car now: the look-ahead points, then offset, speed,
	// front slip and rear slip. The next 6 are its memory: the speed change over each
	// lag, speed versus the best run at this point, and time since it last braked.
	// The next 3 were added later: the slide angle, how many wheels touch the ground,
	// and the vertical speed. Then 2 for the room to the band's right and left edges
	// (see Band.cs; 0 in the sim, and in the game before anything finishes), 3 for the
	// myth's visions (see Myth.cs; 0 without a vision, and in the sim), and last the
	// rays: how much road there is ahead of the car in five directions (see Rays).
	// New brains start with zero weights on every input after the first 9
	// (NN.ClearInputWeights): with random weights there, the memory inputs drowned out
	// the steering and slowed learning.
	public static readonly int NowCount = LookAhead.Length + 4;
	public static readonly int MemoryCount = Lags.Length + 2;
	public const int BodyCount = 3;
	public const int BandCount = 2;
	// The rays, in degrees off straight ahead (negative: to the left). Each reads how far
	// the car could go that way before leaving the road, over RayReach meters, so 1 is
	// clear road for RayReach or more and 0 is no road at all (or the car is off it). In
	// the game the road is the map's blocks (TrackBlocks.Cast); in the sim it is the
	// track's band (Car.Cast). With no map they read 0.
	public static readonly float[] RayAngles = { -60f, -25f, 0f, 25f, 60f };
	public const float RayReach = 100f;      // meters
	public const float RayStep = 2f;         // meters between the points a ray tests
	public static readonly int RayCount = RayAngles.Length;
	public static readonly int InputCount = NowCount + MemoryCount + BodyCount + BandCount + Myth.Count + RayCount;

	public const float SpeedScale = 100f;    // m/s that counts as 1.0
	public const float OffsetScale = 10f;    // meters that counts as 1.0
	public const float ChangeScale = 50f;    // m/s of speed difference that counts as 1.0 (the most)
	public const float BrakeScale = 5f;      // seconds since braking that counts as 1.0 (the most)
	public const float VerticalScale = 20f;  // m/s up or down that counts as 1.0 (the most)

	// Position, forward and right vectors in route units; speed in m/s; slip 0 (gripping)
	// to 1 (sliding), for the front and rear axles. sidewaysMs is the car's speed to its
	// right (negative: to its left), grounded the share of wheels on the ground (0 to
	// 1), verticalMs its speed upward (negative: falling).
	// metersPerUnit converts route units to meters (0.2 in the sim, 1 in the game).
	// memory is this run so far, now the race time in seconds; reference is the best
	// run's speed along the line (null if there is none yet), and along is where the
	// car is on that line, in the units the reference was made in. band is the track's
	// band (null if there is none; the game's routes are in meters, so it is in meters).
	// vision is the myth's three inputs (null: none), rays the rays' (null: none; see Rays).
	public static float[] Compute(Route route, float s, float qx, float qy,
		float x, float y, float fwdX, float fwdY, float rightX, float rightY,
		float speedMs, float frontSlip, float rearSlip, float sidewaysMs, float grounded, float verticalMs, float metersPerUnit,
		DriveMemory memory, float now, SpeedProfile reference, float along, Band band, float[] vision, float[] rays)
	{
		float[] inputs = new float[InputCount];
		for(int i = 0; i < LookAhead.Length; i++)
		{
			float px, py;
			route.PointAt(s + LookAhead[i] / metersPerUnit, out px, out py);
			float dx = px - x, dy = py - y;
			float ahead = dx * fwdX + dy * fwdY;
			float side = dx * rightX + dy * rightY;
			inputs[i] = (float)(Math.Atan2(side, ahead) / Math.PI);   // -1 left .. +1 right
		}

		// How far the line is to the car's right (negative: to its left).
		float off = ((qx - x) * rightX + (qy - y) * rightY) * metersPerUnit / OffsetScale;
		inputs[LookAhead.Length] = Math.Max(-3f, Math.Min(3f, off));
		inputs[LookAhead.Length + 1] = speedMs / SpeedScale;
		inputs[LookAhead.Length + 2] = Math.Max(0f, Math.Min(1f, frontSlip));
		inputs[LookAhead.Length + 3] = Math.Max(0f, Math.Min(1f, rearSlip));

		// Memory: positive means faster now than then (or than the best run here).
		for(int i = 0; i < Lags.Length; i++)
			inputs[NowCount + i] = Change(speedMs - memory.SpeedAt(now - Lags[i]));
		inputs[NowCount + Lags.Length] = reference != null ? Change(speedMs - reference.At(along)) : 0f;
		inputs[NowCount + Lags.Length + 1] = Math.Max(0f, Math.Min(1f, (now - memory.lastBrake) / BrakeScale));

		// The body: the slide angle (sideways speed over speed: 0 going straight where
		// it points, 1 going sideways to the right, -1 to the left), wheels on the
		// ground, and vertical speed.
		int b = NowCount + MemoryCount;
		inputs[b] = Math.Max(-1f, Math.Min(1f, sidewaysMs / Math.Max(speedMs, 5f)));
		inputs[b + 1] = Math.Max(0f, Math.Min(1f, grounded));
		inputs[b + 2] = Math.Max(-1f, Math.Min(1f, verticalMs / VerticalScale));

		// The band: meters of room to its right and left edges, scaled like the offset
		// (negative: past that edge).
		if(band != null)
		{
			float right, left;
			band.Room(route, s, qx, qy, x, y, fwdX, fwdY, rightX, rightY, out right, out left);
			inputs[b + BodyCount] = Math.Max(-3f, Math.Min(3f, right * metersPerUnit / OffsetScale));
			inputs[b + BodyCount + 1] = Math.Max(-3f, Math.Min(3f, left * metersPerUnit / OffsetScale));
		}
		if(vision != null) Array.Copy(vision, 0, inputs, b + BodyCount + BandCount, Myth.Count);
		if(rays != null) Array.Copy(rays, 0, inputs, b + BodyCount + BandCount + Myth.Count, RayCount);
		return inputs;
	}

	// The rays' inputs. cast(dirX, dirY) gives how many meters of road there are from the
	// car in that direction (a unit vector, in route units), up to RayReach.
	public static float[] Rays(Func<float, float, float> cast, float fwdX, float fwdY, float rightX, float rightY)
	{
		float[] r = new float[RayCount];
		for(int i = 0; i < RayCount; i++)
		{
			double a = RayAngles[i] * Math.PI / 180;
			float dx = (float)(Math.Cos(a) * fwdX + Math.Sin(a) * rightX), dy = (float)(Math.Cos(a) * fwdY + Math.Sin(a) * rightY);
			r[i] = Math.Max(0f, Math.Min(1f, cast(dx, dy) / RayReach));
		}
		return r;
	}

	private static float Change(float ms)
	{
		return Math.Max(-1f, Math.Min(1f, ms / ChangeScale));
	}
}
