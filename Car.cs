using System;

// What the brain asks for. Gas and brake are on/off; steering is analog, -1 (full left)
// to +1 (full right), which TMInterface passes to the game as analog steering.
//
// The brain has 3 outputs:
//   0  gas when above 0, brake when below -0.5 (the first brains had only this one)
//   1  steering
//   2  brake when above 0, so the brain can hold gas and brake together
// Output 2 starts switched off: zero weights and a bias of BrakeOff, so a new or
// widened brain drives exactly as it did with 2 outputs until evolution turns it on.
public struct Controls
{
	public const int OutputCount = 3;
	public const int BrakeOutput = 2;
	public const float BrakeOff = -0.5f;

	public bool Gas, Brake;
	public float Steer;

	public static Controls FromOutputs(float[] outputs)
	{
		Controls c;
		c.Gas = outputs[0] > 0f;
		c.Brake = outputs[0] < -0.5f || (outputs.Length > BrakeOutput && outputs[BrakeOutput] > 0f);
		c.Steer = Math.Max(-1f, Math.Min(1f, outputs[1]));
		return c;
	}

	// A new random brain: the inputs after the first `NowCount` and the brake output
	// start unused (see Sensors and above).
	public static void StartUnused(NN brain)
	{
		brain.ClearInputWeights(Sensors.NowCount);
		brain.ClearOutput(BrakeOutput, BrakeOff);
	}

	public override string ToString()
	{
		return (Gas ? "G" : "-") + (Brake ? "B" : "-") + " steer " + Steer.ToString("0.00");
	}
}

// A car in the 2D sim. Positions are in pixels (Track.MetersPerPixel converts);
// the physics runs in meters and seconds.
//
// The physics is a "bicycle model": one front and one rear axle, each with a grip
// limit. Steering asks the front tires for sideways force; when an axle is asked
// for more than its limit, it slides. Front sliding is understeer (the car runs wide),
// rear sliding is oversteer (the tail steps out). Braking moves weight forward, which
// gives the front more grip and the rear less, so braking into a corner can start a drift.
public class Car
{
	// Engine and brakes (m/s and m/s^2)
	public const float EngineAccel = 16f;      // at standstill, fading to 0 at TopSpeed
	public const float TopSpeed = 85f;         // about 306 km/h
	public const float BrakeDecel = 30f;
	public const float RollDrag = 0.02f;       // per second, while coasting

	// Grip and handling
	public const float GripAccel = 30f;        // most sideways acceleration the tires give, about 3 g
	public const float CgToFront = 1.3f;       // meters from the center of mass to each axle
	public const float CgToRear = 1.5f;
	public const float YawInertia = 1.5f;      // per unit of mass (m^2)
	public const float FrontStiffness = 110f;  // sideways force per radian of tire slip angle
	public const float RearStiffness = 130f;
	public const float RearGripBonus = 1.1f;   // rear grips a bit more, so the car is stable at the limit
	public const float BrakeWeightShift = 0.3f;
	public const float MaxSteerAngle = 0.5f;   // radians at standstill
	public const float SteerFalloff = 20f;     // m/s: the steering angle halves at this speed
	public const int Substeps = 2;             // physics steps per 1/60 s tick

	// Run rules
	public const float Radius = 5f;                                 // px
	public const float MaxSpeed = TopSpeed / Track.MetersPerPixel;  // px/s, used for scoring
	public const float TimeLimit = 30f;     // at least; longer tracks get more (see timeLimit)
	public const float StallTime = 2.5f;    // seconds without progress before the run ends

	public NN brain;
	public float x, y, heading;
	public float speed;               // forward speed, m/s
	public float lateral;             // sideways speed, m/s (positive: sliding right)
	public float yawRate;             // radians per second (positive: turning right)
	public float frontSlip, rearSlip; // 0 = gripping, 1 = sliding hard
	public bool alive = true, finished, crashed;
	public float distance, bestDistance, time, finishTime, sinceProgress;
	public float timeAtBest;        // when bestDistance was reached
	public float[] inputs = new float[Sensors.InputCount];
	public Controls controls;
	public readonly DriveMemory memory = new DriveMemory();   // this run's speeds and braking
	public SpeedProfile reference;                             // the best run's speed along the line, or null

	private readonly float trackLength;
	public readonly float timeLimit;
	private int segIndex;
	private float lastS, lineX, lineY;

	public Car(NN brain, Track track)
	{
		this.brain = brain;
		x = track.center[0].X;
		y = track.center[0].Y;
		heading = track.StartHeading();
		trackLength = track.route.length;
		timeLimit = Math.Max(TimeLimit, 3f * trackLength / MaxSpeed);
		lastS = track.route.Locate(x, y, ref segIndex, out lineX, out lineY);
	}

	// Finishing beats not finishing; among finishers, faster is better.
	public float Plain
	{
		get
		{
			return Scoring.Fitness(finished, distance, trackLength, finishTime, timeLimit, MaxSpeed,
				timeAtBest, 0.1f / Track.MetersPerPixel);
		}
	}

	// The same, less the punishment for speed lost for nothing (see Punish), which the
	// sim only has with --punish. It is worked out once, when the run is over.
	public float punishShare;
	private float punished = -1f;
	public float Punished
	{
		get
		{
			if(punishShare <= 0 || alive) return 0f;
			if(punished < 0)
			{
				int places;
				Punish.Stretch worst;
				punished = Punish.Penalty(Punish.Lost(memory, finished, finishTime, reference, Track.MetersPerPixel, out places, out worst), punishShare);
			}
			return punished;
		}
	}
	public float Fitness { get { return punishShare > 0 ? Math.Max(0f, Plain - Punished * MaxSpeed) : Plain; } }

	// One ray (see Sensors.Rays): meters of road from the car in direction (dx, dy), the
	// road being as far from the line as the car can go without crashing. The sim tests a
	// point every 4 m, twice the game's spacing, which keeps the sim fast; on its 14 m road
	// that is still fine enough.
	const float SimRayStep = 2 * Sensors.RayStep;
	float Cast(Track track, float dx, float dy)
	{
		int seg = segIndex;
		float limit = track.width / 2 - Radius, m = 0;
		while(m < Sensors.RayReach)
		{
			float next = Math.Min(Sensors.RayReach, m + SimRayStep);
			float px = x + dx * next / Track.MetersPerPixel, py = y + dy * next / Track.MetersPerPixel, qx, qy;
			track.route.Locate(px, py, ref seg, out qx, out qy);
			if(Route.Dist(px, py, qx, qy) > limit) break;
			m = next;
		}
		return m;
	}

	public void Update(Track track, float dt)
	{
		Route route = track.route;
		float fx = (float)Math.Cos(heading), fy = (float)Math.Sin(heading);

		// 1. Sense: where the racing line goes next, how far off it we are, speed, sliding,
		//    what its speed and braking were earlier in the run, and how much it slides
		//    sideways. The sim is flat, so all four wheels are always on the ground.
		//    Screen y points down, so the car's right is (-fy, fx).
		float[] rays = Sensors.Rays((dx, dy) => Cast(track, dx, dy), fx, fy, -fy, fx);
		inputs = Sensors.Compute(route, lastS, lineX, lineY, x, y, fx, fy, -fy, fx,
			speed, frontSlip, rearSlip, lateral, 1f, 0f, Track.MetersPerPixel, memory, time, reference, distance, null, null, rays);

		// 2. Think.
		float[] outputs = brain.Think(inputs);
		controls = Controls.FromOutputs(outputs);
		memory.Record(time, distance, speed, controls.Brake, inputs, outputs);

		// 3. Drive.
		float h = dt / Substeps;
		for(int i = 0; i < Substeps; i++) Physics(controls, h);
		time += dt;

		// 4. Score: how far along the line, counting backwards driving as negative.
		float s = route.Locate(x, y, ref segIndex, out lineX, out lineY);
		float delta = s - lastS;
		if(delta < -route.length / 2) delta += route.length;
		else if(delta > route.length / 2) delta -= route.length;
		distance += delta;
		lastS = s;

		if(distance > bestDistance + 1f)
		{
			bestDistance = distance;
			timeAtBest = time;
			sinceProgress = 0;
		}
		else
		{
			sinceProgress += dt;
		}

		float offLine = Route.Dist(x, y, lineX, lineY);
		if(offLine > track.width / 2 - Radius)
		{
			crashed = true;
			alive = false;
		}
		else if(distance >= route.length - 1f)
		{
			finished = true;
			finishTime = time;
			alive = false;
		}
		else if(sinceProgress > StallTime || time > timeLimit)
		{
			alive = false;
		}
	}

	// One physics substep of h seconds.
	private void Physics(Controls c, float h)
	{
		const float L = CgToFront + CgToRear;
		float u = speed, v = lateral, r = yawRate;

		// Less steering angle at speed, like a real car's (and Trackmania's) speed-sensitive steering.
		float delta = c.Steer * MaxSteerAngle / (1f + u / SteerFalloff);
		float cosD = (float)Math.Cos(delta), sinD = (float)Math.Sin(delta);

		// Engine, brakes, rolling drag (forward direction). Brakes oppose the motion;
		// a spun car can roll backwards.
		float accel = -RollDrag * u;
		if(c.Gas) accel += EngineAccel * (1f - u / TopSpeed);
		if(c.Brake) accel -= BrakeDecel * Math.Sign(u);

		float du, dv, dr;
		if(u * u + v * v < 4f)
		{
			// Too slow for tire slip to mean anything: roll where the wheels point.
			r = u * (float)Math.Tan(delta) / L;
			v = 0;
			frontSlip = rearSlip = 0;
			du = accel;
			dv = 0;
			dr = 0;
		}
		else
		{
			// Grip limit of each axle, from its share of the weight (shifted forward by braking).
			float shift = c.Brake ? BrakeWeightShift : 0f;
			float frontMax = GripAccel * CgToRear / L * (1f + shift);
			float rearMax = GripAccel * CgToFront / L * RearGripBonus * (1f - shift);

			// Slip angle: the angle between where each axle's tires point and where they move.
			// The forward speed is taken as positive so a car rolling backwards still makes sense.
			float au = Math.Max(Math.Abs(u), 0.5f);
			float alphaF = (float)Math.Atan2(v + CgToFront * r, au) - delta;
			float alphaR = (float)Math.Atan2(v - CgToRear * r, au);

			// Sideways force wanted (linear in slip angle) versus what the tires can give.
			float wantF = -FrontStiffness * alphaF, wantR = -RearStiffness * alphaR;
			float forceF = Math.Max(-frontMax, Math.Min(frontMax, wantF));
			float forceR = Math.Max(-rearMax, Math.Min(rearMax, wantR));

			// How much each axle is sliding: 0 while the force fits, 1 at twice the limit.
			frontSlip = Math.Max(0f, Math.Min(1f, Math.Abs(wantF) / frontMax - 1f));
			rearSlip = Math.Max(0f, Math.Min(1f, Math.Abs(wantR) / rearMax - 1f));

			du = accel - forceF * sinD + v * r;
			dv = forceF * cosD + forceR - u * r;
			dr = (CgToFront * forceF * cosD - CgToRear * forceR) / YawInertia;
		}

		float newU = u + du * h;
		if(c.Brake && !c.Gas && Math.Sign(newU) != Math.Sign(u)) newU = 0;   // brakes stop the car, never reverse it
		if(u * u + v * v < 4f) newU = Math.Max(0f, newU);                    // no reversing from a standstill
		u = newU;
		v += dv * h;
		r += dr * h;
		heading += r * h;

		// Move: forward speed along the heading, sideways speed along the car's right side.
		float cosH = (float)Math.Cos(heading), sinH = (float)Math.Sin(heading);
		x += (u * cosH - v * sinH) * h / Track.MetersPerPixel;
		y += (u * sinH + v * cosH) * h / Track.MetersPerPixel;

		speed = u;
		lateral = v;
		yawRate = r;
	}
}

public static class Scoring
{
	// A finish is worth the whole route plus speedBonus for every second under the time limit.
	// A run that didn't finish is worth the distance it covered, plus a small tiebreak:
	// tieBreak for every second under the time limit when it got that far. The tiebreak
	// is small (0.1 m per second), so it only decides between cars that got about as far,
	// like the ones that all reach the end of the line but are too slow to finish.
	public static float Fitness(bool finished, float distance, float routeLength,
		float finishTime, float timeLimit, float speedBonus, float timeAtBest, float tieBreak)
	{
		if(finished) return routeLength + (timeLimit - finishTime) * speedBonus;
		if(distance <= 0) return 0;
		return distance + Math.Max(0, timeLimit - timeAtBest) * tieBreak;
	}
}
