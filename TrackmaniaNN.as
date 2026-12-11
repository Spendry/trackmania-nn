// TrackmaniaNN link: a TMInterface 2 plugin for TrackMania Nations Forever.
// The trainer copies it to Documents\TMInterface\Plugins\ by itself.
//
// It listens on 127.0.0.1, port = the TMInterface variable tmnn_port (default 8500;
// each game window gets its own, set when the trainer launches it). Every
// StepMs of race time it sends the car's state and waits for the trainer's
// answer, so the game never runs ahead of the brain, at any game speed.
//
// It takes the trainer's connection both every frame and every race step: a
// minimized window draws no frames, but its race still runs, so a window left
// minimized in a race can still start training. One minimized in the menus can't.
//
// All numbers are little-endian 32-bit.
// Plugin -> trainer:
//   1 STEP: raceTime ms, checkpoints passed, checkpoint total (0 until the first
//           checkpoint), finished (0/1),
//           finish time ms, wheels bitmask (sliding 1 FL, 2 FR, 4 RL, 8 RR; on the
//           ground 16 FL, 32 FR, 64 RL, 128 RR; 256 always, saying the ground bits are sent;
//           512 the car's body has touched a wall since the step before; 1024 always,
//           saying the wall bit is sent),
//           then floats: position x y z, velocity x y z, rotation matrix
//           (x.x x.y x.z y.x y.y y.z z.x z.y z.z). The trainer must answer.
//   2 IDLE: game state. Sent twice a second while no race is running.
// Trainer -> plugin, as the answer to a STEP:
//   0 PASS   nothing changes (a person can drive)
//   1 INPUT  steer (-65536 .. 65536), gas (0/1), brake (0/1)
//   2 RESTART back to the start of the run, by rewinding to it
//   3 START   a real restart of the race, as the Delete key does. The game's own
//             replay of a run begins there; its recorder runs on through every rewind.
// Trainer -> plugin, any time:
//   10 COMMAND  length, then that many bytes: a TMInterface console command

const string HOST = "127.0.0.1";
const int StepMs = 20;
const uint ReplyTimeoutMs = 5000;

Net::Socket@ server = null;
Net::Socket@ client = null;
uint16 listenPort = 0;
SimulationState@ startState = null;
bool finished = false;
int finishTime = 0;
int cpTarget = 0;   // checkpoints in the map, finish included; known after the first one
bool wallTouched = false;   // the car's body has touched a wall since the last step sent
uint64 lastIdle = 0;

PluginInfo@ GetPluginInfo()
{
    PluginInfo info;
    info.Name = "TrackmaniaNN link";
    info.Author = "S. Pendry";
    info.Version = "1.3";
    info.Description = "Sends the car's state to the TrackmaniaNN trainer and drives with its answers.";
    return info;
}

void Main()
{
    RegisterVariable("tmnn_port", 8500);
    ExecuteCommand("set unfocused_fps_limit false");
    ExecuteCommand("set skip_map_load_screens true");
    ExecuteCommand("set autorewind false");
}

void OnDisabled()
{
    @client = null;
    @server = null;
}

// Keeps the server listening on tmnn_port and takes the trainer when it connects.
void Link()
{
    uint16 port = uint16(GetVariableDouble("tmnn_port"));
    if (server is null || port != listenPort) {
        @client = null;
        @server = Net::Socket();
        if (!server.Listen(HOST, port)) {
            @server = null;
            return;
        }
        listenPort = port;
        log("TrackmaniaNN link: listening on port " + port);
    }
    if (client is null) {
        Net::Socket@ s = server.Accept(0);
        if (s is null) return;
        @client = s;
        client.NoDelay = true;
        log("TrackmaniaNN link: trainer connected");
    }
}

// Every frame: keep the link, run the trainer's commands, say when no race is running.
void Render()
{
    Link();
    while (client !is null && client.Available >= 4) {
        int type = client.ReadInt32();
        if (!HandleCommand(type)) Drop("unexpected message " + type);
    }

    SimulationManager@ sim = GetSimulationManager();
    if (client !is null && (sim is null || !sim.InRace) && Time::Now - lastIdle > 500) {
        lastIdle = Time::Now;
        if (!client.Write(int(2)) || !client.Write(int(GetCurrentGameState()))) Drop("write failed");
    }
}

bool HandleCommand(int type)
{
    if (type != 10) return false;
    int len = WaitInt();
    if (client is null) return true;
    string command = client.ReadString(uint(len));
    ExecuteCommand(command);
    return true;
}

void Drop(const string &in why)
{
    log("TrackmaniaNN link: trainer disconnected (" + why + ")");
    @client = null;
}

// Waits for 4 bytes and reads them, or drops the trainer after ReplyTimeoutMs.
int WaitInt()
{
    uint64 start = Time::Now;
    while (client !is null && client.Available < 4) {
        if (Time::Now - start > ReplyTimeoutMs) {
            Drop("no answer");
            return 0;
        }
    }
    if (client is null) return 0;
    return client.ReadInt32();
}

void OnGameStateChanged(TM::GameState state)
{
    // a new map or the menus: the saved start belongs to the old map
    if (state != TM::GameState::LocalRace) {
        @startState = null;
        cpTarget = 0;
    }
}

void OnCheckpointCountChanged(SimulationManager@ sim, int current, int target)
{
    cpTarget = target;
    if (current == target) {
        finished = true;
        finishTime = sim.RaceTime;
        // keep the race going, so the trainer can rewind instead of the game ending it
        sim.PreventSimulationFinish();
    }
}

void OnRunStep(SimulationManager@ sim)
{
    int time = sim.RaceTime;
    if (time < 0) return;   // countdown
    if (time == 0 && startState is null) @startState = sim.SaveState();
    // A touch on a wall can be over within one 10 ms tick of the game, so every tick is
    // looked at, not only the ones a step is sent on.
    TM::SceneVehicleCar@ car = sim.SceneVehicleCar;
    if (car !is null && car.HasAnyLateralContact) wallTouched = true;
    if (time % StepMs != 0) return;
    if (client is null) Link();   // a minimized window has no frames to do it in
    if (client is null) return;

    TM::PlayerInfo@ player = sim.PlayerInfo;
    TM::HmsStateDyna@ dyna = sim.Dyna.CurrentState;
    SimulationWheels@ wheels = sim.Wheels;
    int sliding = 0;
    if (wheels.FrontLeft.RTState.IsSliding) sliding |= 1;
    if (wheels.FrontRight.RTState.IsSliding) sliding |= 2;
    if (wheels.BackLeft.RTState.IsSliding) sliding |= 4;
    if (wheels.BackRight.RTState.IsSliding) sliding |= 8;
    // Which wheels touch the ground: 16 front left, 32 front right, 64 rear left,
    // 128 rear right. 256 says these bits are sent, so the trainer can tell an older
    // plugin (no ground bits, the car is on the ground) from a car in the air.
    sliding |= 256;
    if (wheels.FrontLeft.RTState.HasGroundContact) sliding |= 16;
    if (wheels.FrontRight.RTState.HasGroundContact) sliding |= 32;
    if (wheels.BackLeft.RTState.HasGroundContact) sliding |= 64;
    if (wheels.BackRight.RTState.HasGroundContact) sliding |= 128;
    // 512: the body has touched a wall since the last step (the game's lateral contact).
    // 1024 says that bit is sent, so the trainer can tell an older plugin from no touch.
    sliding |= 1024;
    if (wallTouched) sliding |= 512;
    wallTouched = false;

    vec3 pos = dyna.Location.Position;
    vec3 vel = dyna.LinearSpeed;
    mat3 rot = dyna.Location.Rotation;

    bool ok = client.Write(int(1))
        && client.Write(int(time))
        && client.Write(int(player.CurCheckpointCount))
        && client.Write(int(cpTarget))
        && client.Write(int(finished ? 1 : 0))
        && client.Write(int(finishTime))
        && client.Write(int(sliding))
        && client.Write(float(pos.x)) && client.Write(float(pos.y)) && client.Write(float(pos.z))
        && client.Write(float(vel.x)) && client.Write(float(vel.y)) && client.Write(float(vel.z))
        && client.Write(float(rot.x.x)) && client.Write(float(rot.x.y)) && client.Write(float(rot.x.z))
        && client.Write(float(rot.y.x)) && client.Write(float(rot.y.y)) && client.Write(float(rot.y.z))
        && client.Write(float(rot.z.x)) && client.Write(float(rot.z.y)) && client.Write(float(rot.z.z));
    if (!ok) {
        Drop("write failed");
        return;
    }

    // Wait for the answer. Commands that arrive first are run on the way.
    while (client !is null) {
        int type = WaitInt();
        if (client is null) return;
        if (type == 0) return;
        if (type == 1) {
            int steer = WaitInt();
            int gas = WaitInt();
            int brake = WaitInt();
            sim.SetInputState(InputType::Steer, steer);
            sim.SetInputState(InputType::Up, gas);
            sim.SetInputState(InputType::Down, brake);
            return;
        }
        if (type == 2) {
            Restart(sim);
            return;
        }
        if (type == 3) {
            Release(sim);
            sim.GiveUp();
            return;
        }
        if (!HandleCommand(type)) {
            Drop("unexpected message " + type);
            return;
        }
    }
}

// Lets go of every control and forgets the finish, before a run starts again.
void Release(SimulationManager@ sim)
{
    sim.SetInputState(InputType::Steer, 0);
    sim.SetInputState(InputType::Up, 0);
    sim.SetInputState(InputType::Down, 0);
    finished = false;
    finishTime = 0;
    wallTouched = false;
}

void Restart(SimulationManager@ sim)
{
    Release(sim);
    if (startState !is null) sim.RewindToState(startState);
    else sim.GiveUp();   // first run on this map: the start isn't saved yet
}
