using System;
using System.Drawing;
using System.Linq;

// A track seen from above: a centerline with a wall on each side. Either a random
// closed loop, or a real Trackmania track loaded from a recorded route (start to finish).
// Progress is measured as distance along the centerline, like checkpoints in Trackmania.
// Hitting a wall ends the run (in the real game the car bounces instead).
public class Track
{
	public const int Points = 240;
	public const float MetersPerPixel = 0.2f;   // sim scale: 70 px road = 14 m

	public readonly int seed;
	public readonly float width;
	public readonly bool closed = true;
	public readonly string name;
	public PointF[] center, inner, outer;
	public Route route;      // the centerline is the racing line

	public Track(int seed, float width = 70f)
	{
		this.seed = seed;
		this.width = width;
		Random r = new Random(seed);

		// Keep rolling shapes until the tightest corner is wide enough for the walls.
		for(int attempt = 0; ; attempt++)
		{
			Build(r);
			if(MinCornerRadius() > width * 0.75f || attempt > 200) break;
		}
		name = "track " + seed;
	}

	// A real track from a recorded route (meters). The road is widthMeters wide,
	// centered on your racing line. mirror flips it if the game's axes are mirrored
	// compared with the screen (axes.txt says -1).
	public Track(Route real, float widthMeters, bool mirror, string name)
	{
		seed = -1;
		closed = false;
		this.name = name;
		width = widthMeters / MetersPerPixel;
		float sign = mirror ? -1 : 1;
		center = Enumerable.Range(0, real.Count)
			.Select(i => new PointF(real.xs[i] / MetersPerPixel, sign * real.ys[i] / MetersPerPixel)).ToArray();
		BuildWalls();
		route = new Route(center.Select(p => p.X).ToList(), center.Select(p => p.Y).ToList(), false);
	}

	private void Build(Random r)
	{
		const float cx = 480f, cy = 390f, R = 230f, stretchX = 1.45f;
		int harmonics = 4;
		double[] amp = new double[harmonics];
		double[] phase = new double[harmonics];
		for(int k = 0; k < harmonics; k++)
		{
			amp[k] = r.NextDouble() * 0.12;
			phase[k] = r.NextDouble() * Math.PI * 2;
		}

		center = new PointF[Points];
		for(int i = 0; i < Points; i++)
		{
			double a = 2 * Math.PI * i / Points;
			double rad = 1;
			for(int k = 0; k < harmonics; k++) rad += amp[k] * Math.Sin((k + 2) * a + phase[k]);
			rad *= R;
			center[i] = new PointF(cx + (float)(stretchX * rad * Math.Cos(a)), cy + (float)(rad * Math.Sin(a)));
		}

		BuildWalls();
		route = new Route(center.Select(p => p.X).ToList(), center.Select(p => p.Y).ToList(), true);
	}

	private void BuildWalls()
	{
		int n = center.Length;
		inner = new PointF[n];
		outer = new PointF[n];
		for(int i = 0; i < n; i++)
		{
			PointF prev = center[closed ? (i - 1 + n) % n : Math.Max(0, i - 1)];
			PointF next = center[closed ? (i + 1) % n : Math.Min(n - 1, i + 1)];
			float tx = next.X - prev.X, ty = next.Y - prev.Y;
			float len = (float)Math.Sqrt(tx * tx + ty * ty);
			if(len < 1e-5f) len = 1;
			float nx = -ty / len, ny = tx / len;
			float h = width / 2;
			// (nx, ny) points to the driver's right: into the loop for the random tracks
			inner[i] = new PointF(center[i].X + nx * h, center[i].Y + ny * h);
			outer[i] = new PointF(center[i].X - nx * h, center[i].Y - ny * h);
		}
	}

	private float MinCornerRadius()
	{
		float min = float.MaxValue;
		for(int i = 0; i < Points; i++)
		{
			// circle through three neighbouring points, a few apart to smooth noise
			PointF a = center[Wrap(i - 3)], b = center[i], c = center[Wrap(i + 3)];
			float ab = Dist(a.X, a.Y, b.X, b.Y), bc = Dist(b.X, b.Y, c.X, c.Y), ca = Dist(c.X, c.Y, a.X, a.Y);
			float cross = Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X));
			if(cross < 1e-4f) continue;
			min = Math.Min(min, ab * bc * ca / (2 * cross));
		}
		return min;
	}

	public static int Wrap(int i)
	{
		return ((i % Points) + Points) % Points;
	}

	public static float Dist(float ax, float ay, float bx, float by)
	{
		float dx = bx - ax, dy = by - ay;
		return (float)Math.Sqrt(dx * dx + dy * dy);
	}

	public float StartHeading()
	{
		return (float)Math.Atan2(center[1].Y - center[0].Y, center[1].X - center[0].X);
	}
}
