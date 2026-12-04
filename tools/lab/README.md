# Offline replay lab

Replays a solver input captured in game, at any integration step, without running the game.

## Why

Flying the same mission twice cannot compare two step sizes. Shooter and target are both moving, so
the second run has different launch geometry. On a long sea-skimming shot, 100 m of range is already
0.37 s of flight time. Each round also rolls its own motor performance (`Missile.cs`,
`_motorPerformance = 1.02 - rand/25`), worth up to ±2% of flight time. Both effects are bigger than
the difference being measured.

Replaying one captured input removes both. Every solve reads the same values, so any difference
between two rows comes from the step size alone.

## Capturing an input

Turn on `TraceFlightModel` in the mod's config and fire. Each traced round writes one file to
`BepInEx/AutoTOT-solve/`, next to the `sim-launch` and `sim-track` log lines.

`FlightTime.SolveInput` is a pure value. The step loop reads no Unity API and no mutable game state.
The dump holds:

- the configured loft ceiling;
- the range-dependent altitude chosen by `MissileSimulator.SearchOptimalLoftAltitude`, and the Kappa
  nodes it produces;
- the raw terminal altitude and mode, `LoftToSkim`, and the target type, so terminal waypoint rules
  need not be guessed.

That struct plus its recorded ammunition fields determine an estimate exactly.

## Commands

All commands run as `dotnet run -- <command> ...`. `-` in place of a directory means the stored
corpus, so `score -` is the usual command.

| command | what it does |
|---|---|
| `<dump-dir-or-file> [step ...]` | sweep one round, or a folder of them, across step sizes |
| `score <corpus-dir> [step ...]` | score the corpus against what the rounds actually flew |
| `import <capture-dir> [corpus-dir]` | merge fresh captures into the stored corpus |
| `index [corpus-dir]` | rebuild the corpus index |
| `trace <solveinput-file> [step]` | replay one round with the full step trace |
| `leadcheck <run-or-capture-dir> [...]` | check the lead-intercept port against flown guard frames |
| `pathcmp <solveinput-file> [--no-hull] [--time]` | model flight beside recorded flight, matched on distance |
| `stepcmp <solveinput-file> [stepA] [stepB] [every-s] [--raw t0 t1]` | model flight at two step sizes, side by side |
| `popcheck <result-file-or-dir> [...]` | waypoint look-ahead against the game's steering points |
| `kappacheck <result-file-or-dir> [...]` | kinematic loft steering against the live KappaLoft curve |
| `motor <solveinput-file> [scale ...]` | how much the answer moves with the thrust roll |
| `climb <solveinput-file>` | recorded altitude and speed beside the model's |
| `selftest [corpus-dir]` | focused assertions |
| `parity [corpus-dir] [--launch-estimate]` | check the lab replays the model the game ran |
| `readouts [corpus-dir] [--rounds]` | the game's own map readouts against the flight |
| `schedule <runs-dir> [...]` | score launch timing, not flight time |

With no steps given, sweeps use 0.1 (production), 0.05, 0.0333333 and 0.0166667 (the game's 30 Hz
and 60 Hz physics steps), and 0.005.

### score

`AUTOTOT_SCORE_CSV=<file>` writes one keyed row per round next to the table:

`key,label,actualFlight,offlineEst,offGap,motor,grouped,schema,flownRail,scored,formation,targetRounded,diveStartU,finalFlightStartU,offGapAtStep,hullArrival,arrivalFlatM,heightAt202M`

- `flownRail` is 1 for a round replayed on the rail it flew (see [launch rail](#launch-rail)).
- `diveStartU` and `finalFlightStartU` are the flat distances to the ship where the first sweep column
  entered the terminal phase and the final flight. -1 means never. Read them against the recorded
  `StageEvents`.
- `offGapAtStep` is the table's `offGap@step`. Blank when the round has no comparable step.
- `hullArrival` is 1 when a hull was applied. `arrivalFlatM` is the flat distance from the target's
  centre at the end. `heightAt202M` is the round's height above the target's centre on its first step
  inside 3 u.

The table has no key column, so use the CSV to join a row back to its capture. You need that join
for "why do this family's rounds disagree with each other". The table alone answers "how far is this
family from the game".

### trace

The first line is the waypoint route the replay flies, or `none` when the capture predates routes.
Use this to find which phase a disagreement starts in. `--motor <value>` replays at a chosen motor
multiplier. Two traces of one input at two multipliers isolate the model's response to thrust. A live
salvo cannot do that, because its rounds differ in geometry too.

### leadcheck

Feeds each guard frame's recorded known target, known velocity, position, speed and travelled
distance through `FlightTime.LeadInterceptTime`. Compares the result with the intercept point the
game recorded on that frame, overall and at the last frame before each stage change.

Launch-state frames miss by design. The game computes no lead before ToBearing, so their recorded
point is still the launch aim point.

### pathcmp

Each recorded `FlightTrack` sample and stage event gets the model's height, speed and pitch at the
same flat distance to the target's centre, plus `dt`: the model's time there minus the real time. If
`dt` jumps between two rows, the timing error was made between them.

It replays the way `score` does: flown rail, rounded target velocity, motor roll, recorded steps.

- `--no-hull` ends the replay 3 u from the target's centre instead of at the hull.
- `--time` matches rows by time since launch instead of distance. Use it for a speed error (`dt` then
  reads zero).

### stepcmp

Shows flat distance, height, speed and pitch at common times for two steps, plus the flat difference
in seconds. `--raw t0 t1` prints every step of both flights in that window, with flat closure and how
far the flown and wanted headings are from the target bearing.

### popcheck

The guard track records the game's `DesiredPosition` (1.5 s ahead) and `FuturePosition` (8 s ahead).
`popcheck` feeds each frame's state into `FlightTime.WaypointPointAtTime` on every frame whose
look-ahead reaches a terminal pop-up leg. It prints the recorded heights beside the port's, with the
pop-up look-ahead off and on.

### kappacheck

On every ToBearing and MaintainLoftAlt guard frame, compares the recorded `DesiredPosition` height
with:

- a port of `Waypoint.GetOrComputeLoftParams` and `GetKappaLoftAltitude`, fed the frame's state;
- the model's Kappa-block command at the same state;
- the model's own curve, run through the game's look-ahead arithmetic.

### motor

The scorer replays each round with the motor multiplier it flew, to remove the thrust roll. That
only works if the model responds to thrust like the game does. `motor` sweeps one input across
several multipliers and reports `d(estimate)/d(motor)`, in seconds per unit and as a multiple of the
flight time.

The game's figure is near 1.15 times the flight on every family measured so far. A model figure far
from that points to a defect in that weapon's thrust or drag handling, not in the motor term.

### climb

Peak altitude alone cannot tell two failures apart:

- the recorded climb is **still rising** when the round turns over: it ran out of distance, and
  something the model does not apply limits the climb rate;
- the climb **flattens early and holds**: it was commanded lower than the model thinks.

They need different fixes, and `climb` tells them apart. It needs the `Track` series, so older
captures must be re-flown. It prints speed as well as altitude, because a timing difference is
either a path difference or a speed difference.

### selftest

Checks the stage and Kappa selectors, the waypoint route builder, and legacy capture reconstruction.

### parity

Every offline score assumes the lab flies the model the game ran. `parity` checks it.

`rich-flight-v3` inputs record `InGameEstimate` (what the mod's step loop returned for that input)
and `InGameStep` (its step, 0.1 s in production). The lab replays the input at that step with motor
1.0, as the in-game estimator assumes. It reports any round off by more than 0.0005 s.

Only captures from a build of the lab's current source can match. An older capture replays
different code.

`--launch-estimate` falls back to `EstAtLaunch` for captures without `InGameEstimate`. On the builds
that made those captures, that value came through the estimate cache, so it can belong to an
earlier solve from a slightly different position. A one- or two-step (0.1 s) difference against it
says nothing about the lab. Current builds solve it from the round's own launch state, with no cache.

### readouts

Compares the two flight times the game's tactical map shows with the recorded flight and with
`EstAtLaunch`, per family. `GameTooltipEst` is the hover tooltip. `GameAttackLineEst` is the attack
line. Only captures that carry these fields are read. Grouped salvos are scored on their last round.

### schedule

Reads a folder of live-test runs (AutoTOT's `tools/livetest/runs`) and joins each round's launch time
to its order's registration. It compares two predictions of when each round leaves:

- the coordinator's shot interval and release lead;
- a per-round simulation of the game's launcher gates (`LaunchSchedule.Simulate` in `LabSchedule.cs`).

```
dotnet run -- schedule <runs-dir> [--overhead s] [--last-round-waits] [--last-round-waits-for sys,sys] [--orders]
```

The error is recorded minus predicted launch offset, averaged over a unit's rounds (the last round
for a grouped salvo). A unit is either an order fired alone on its ship's weapon system, or every
order that shared that system in the run. The coordinator centres a shared launch clock's rounds as
one ripple, which is why they count as one unit.

Two errors print:

- from each order's release: this moves the time on target;
- from the unit's own first launch: this separates cadence from the first round's lead.

`AUTOTOT_SCHEDULE_CSV=<file>` writes a row per order. FireRate and salvo settings come from the
installed game's `weapons.ini`.

## Switches for A/B runs

### Corrections that are on

These are on by default, and all but the last are in the mod. Each switch turns one off.

| switch | with the switch set |
|---|---|
| `AUTOTOT_NO_WAYPOINT_LEGS=1` | non-kinematic rounds use the altitude-command law instead of the waypoint route |
| `AUTOTOT_NO_LEAD_SWITCH=1` | stage switches measure to the ship, not to the lead intercept point |
| `AUTOTOT_NO_HULL_ARRIVAL=1` | every replay ends 3 u from the target's centre, not at its hull |
| `AUTOTOT_NO_POPUP_LOOKAHEAD=1` | a look-ahead that reaches a pop-up leg takes the leg's end height, not the leg's own curve and climb limit (`Waypoint.CalculateFuturePointRecursive`) |
| `AUTOTOT_NO_POPUP_CLAMP=1` | an active pop-up leg is no longer held to its pop-up angle below 0.95 progress |
| `AUTOTOT_NO_TERMINAL_TURN_STAGE=1` | the terminal vertical turn rate applies only inside a pop-up leg, not for the whole TerminalApproach stage |
| `AUTOTOT_NO_LIVE_KAPPA=1` | kinematic loft rounds steer by the sampled `AltNodes`, not the live KappaLoft curve |
| `AUTOTOT_NO_ROTATE_DEADBAND=1` | a kinematic surface-target round always turns, even when forward and steering already agree |
| `AUTOTOT_NO_KIN_TERMINAL_LINE=1` | a kinematic Linear terminal leg starts at the geometric onset and flies a pitch latched at entry |
| `AUTOTOT_NO_KIN_LINE_LOOKAHEAD=1` | a kinematic round holds height to the terminal distance, instead of starting down when its 1.5 s look-ahead crosses into the terminal leg |
| `AUTOTOT_NO_SEEKER_BRAKE=1` | the drag brake uses the old stand-in (phase 2, above 613.5 u, pitch below -40°), not the seeker window |
| `AUTOTOT_NO_DOUBLE_CLOCK=1` | the flight time is the loop's float32 clock, not the double sum of its steps |
| `AUTOTOT_NO_TOBEARING_OWN_PITCH=1` | the banking roll budget is added during a ToBearing turn-rate override |
| `AUTOTOT_NO_FLOWN_HEADING=1` | `score` replays on the rail the capture modelled, not the rail flown |

Notes on some of these:

- **Lead switch.** A capture without a recorded switch target derives it from its raw ammunition
  fields. One without `Ammo.MaxLoftAltUnity` (before `rich-flight-v3`) keeps the older rule.
- **Terminal turn stage.** In the default mode, the rate applies from the terminal distance once the
  flight is older than the terminal delay. It is tested against the raw turn rate for a cruise
  missile and the derated rate for a kinematic one. The delay is the capture's `TerminalDelaySec`.
  Older captures take it from `Ammo.TerminalDelay` and `Ammo.MinLaunchRangeInMiles` when an
  enrichment added them, and use 0 otherwise.
- **Live Kappa.** The curve runs from the round's position when its initial phase ends to the leg's
  end point. It is read at the steering point's progress by distance to the target, with no
  `MaxLoftAngle` clamp.
- **Rotate deadband.** Unity's `Vector3.RotateTowards` in `WeaponBase.setCourseTowardsPosition` holds
  the nose when the dot of forward and steering direction is above 1 - 1e-5 (0.256°). The hold never
  applies in the terminal split (angles by `MoveTowards`) or against an air target.
- **Kinematic terminal line.** Every altitude leg of a kinematic round may exceed its angle limits,
  so the round holds height to the boundary. It then steers each step at the 1.5 s point on the line
  from its entry point to the terminal height. Affects `plan_yj-20` and `usn_rim-174b`.
- **Double clock.** The float sum reads early on long flights at small steps: 0.1 s short by 600 s at
  1/60 s. That made the flown-step column look earlier than the 0.1 s production column.

### Counterfactuals (off by default)

These test ideas. None is in the mod.

| switch | with the switch set |
|---|---|
| `AUTOTOT_ARRIVAL_INTERP=1` | arrival is placed inside its step, from the hull slab entry fraction or the 3 u crossing |
| `AUTOTOT_GAME_ROUNDING=1` | each step moves by the velocity the game realises on its float32 grid at the round's physics step, summed in double |
| `AUTOTOT_MOTOR_SUBSTEPS=1` | a kinematic round's thrust and drag integrate in physics-step substeps while the motor burns |
| `AUTOTOT_BURNOUT_SUBSTEPS=1` | only the burnout step integrates in physics-tick substeps |
| `AUTOTOT_LAUNCH_PHASE_RECORDED=1` | `score` uses the recorded end of each round's Launch state as its initial phase |
| `AUTOTOT_THRUST_FRAMES=n` | the motor clock comes from the recorded `FlightTrack` rows under 5 s, each gap split into `n` frames |
| `AUTOTOT_THRUST_LAG=s` | the motor clock lags by `s` seconds after those rows, or everywhere when frames are unset |

`score` sets the physics step per round from the capture.

**The thrust switches.** The game's motor clock is `GameTime.missionElapsedTime`. It advances once
per rendered frame. Every tick in a frame reads the time the frame began, so a booster burns on to
the end of the frame its nominal end falls in. Two special lag values:

- `AUTOTOT_THRUST_LAG=auto`: half a frame of game time at the round's `MaxCompression` and 60 fps;
- `AUTOTOT_THRUST_LAG=recorded`: the round's own `ThrustClockLagSec`, a key only an enrichment writes
  (0 when absent).

The overrun is zero at a steady frame rate and random at an irregular one. So `recorded` replays a
per-round input, like the motor roll. `auto` is kept only as the test showing an expected lag does
not belong in the estimator. `score` and `pathcmp` read both.

## Residual sign

Timing residuals use the mod's convention: **actual flight time minus estimate**. Positive means the
model predicted too little time.

There are two residuals with different names, because they use different estimates:

- `actualMinusLaunchEstimate` in `index.csv` compares the flight with `EstAtLaunch`, the estimate the
  installed mod recorded at launch;
- `offGap@...` in `score` compares the flight with the current offline replay, using the round's
  recorded motor multiplier. `offGap@step` uses its recorded steady physics step.

They can differ even for the same round. Never swap one for the other.

## Capture contents

### Recorded tracks

- **`FlightTrack`** (`rich-flight-v1` and later): sampled at the log cadence, every 0.25 s for 5 s,
  every 1 s to t+20, then every 7 s. Fields:
  `t:px:py:pz:speed:pitch:heading:stage:flatM:slantM:tx:ty:tz:targetCourse:targetSpeed:groupActive:groupLeader:groupSpeed`.
  Positions are Unity units. Target-relative distances are metres. This keeps missile path, target
  path, attitude, stage and formation data after the game log rotates.
- **`StageEvents`**: one per transition, `t:old>new:flatU:slantM:altU:speedKn`.
- **`GroupChanges`**: discrete group and leader changes. The commanded group speed stays in
  `FlightTrack`.
- **`WaypointTrack`** (`v1` and `v2` only): every 1 s from 35 to 65 s after launch, fields
  `t:mode:pitch:verticalSpeed:desiredY:futureY:num3:num7:num8:x:boundary`, copying the live
  `Missile.SetMissileCourse` pre-apex guard. `v3` drops it; `GuardTrack` holds every field.
- **`GuardTrack`** (`v2` and later): the same guard recomputed term for term from launch on. Sampled
  every 0.5 s to t+120, every 5 s after, and on both sides of any change in its discrete state
  (stage, active waypoint, pitch mode, each of the three tests, the result). Field order is in
  `GuardTrackFields`. Vectors are `x,y,z` in Unity units. The last field of each line is `cadence`,
  `change` or `before`.

`WaypointTrack` and `GuardTrack` are diagnostic only. Offline replay does not read them.

### Step changes

`StepChanges` lists `t:step` for every physics step the round flew under, starting with its launch
step. `MinFlownStep` and `MaxFlownStep` only say a change happened. This says when.

That matters: a step change is the biggest single reason the corpus drops a round (59 of 94
exclusions). A change at t+0.3, while the frame rate settles after a mission load, is a different
fact from one at apex under load.

The scoring replay flies the timeline. A round whose step changed is no longer excluded. Its
`offGap@step` replays the recorded timeline, and its reported flown step is the time-weighted mean.
A capture from before this field has no timeline and is still excluded.

### Route fields and provenance

`rich-flight-v3` inputs add the last raw fields the waypoint route needs (`Ammo.TerminalDiveDistance`,
`Ammo.MaxLoftAltUnity`, `Ammo.GroupLeaderAltUnity`), the route the mod built (`WaypointLegs`), and
`GroupLeader`. The replay rebuilds the route from the raw fields and warns `route mismatch` if it
differs. A capture missing any raw route field replays with the older altitude-command law.

Both files carry `AmmoFingerprint`, an FNV-1a hash of every raw ammunition field the flight models
use. The `.solveinput` keeps those raw fields next to their resolved `SolveInput` values. This tells
apart two versions of a modded missile with the same name. The fingerprint is for change detection,
not security.

Older kinematic-loft captures lack the resolved-altitude fields. The lab rebuilds them in memory with
the game assembly's own optimizer and node builder before replay. It never uses `.result` timing or
peak data as input.

### Launch rail

The game picks which canister a round leaves from after the solve. A ship with two opposed launchers
for one ammunition can fire from the other one. Captures before `e90c13f` recorded the canister the
solve named, which is 180° off on a Spruance Harpoon and worth 5 to 6 s of false gap. So the scorer
replays such a round on the rail it actually flew, just as it uses the flown motor multiplier.

The flown heading is the first sample of the round's `FlightTrack`. The opening attitude is rebuilt
from it with the mod's `FlightTime.YawOf`, the same function the mod now uses at capture. `selftest`
checks that rebuild against every recorded attitude.

It only applies above a 90° disagreement. In the corpus the two headings either agree to 0.05°,
differ by a steady 2.5° (`wp_ss-n-3`), or differ by 180°. So the threshold picks out exactly the
other-launcher rounds. `score` lists every round it replayed this way. `parity` never substitutes,
because it checks the input as solved.

## The corpus

`corpus/` next to this README holds the stored rounds, one text pair per round, checked in. The game
writes fresh captures to `BepInEx/AutoTOT-solve/`. `import` copies complete pairs and never
overwrites, so re-importing is safe. `index.csv` is generated by `index`. Never edit it by hand.

The index is sorted by kinematics class (`kinematic` first), ammunition, capture time and key. Its
first columns are provenance: `kinematics`, `modBuild`, `artifactSha256`, `captureSchema`,
`buildNote`. New captures record the assembly MVID as `ModBuild`, which tells apart dev builds with
the same public version. `build-map.csv` maps older captures to DLL hashes where the installed DLL is
known. The rest stay `unknown`.

Each round has two files:

- `.solveinput`: written when the round was solved;
- `.result`: written when it landed. It holds the actual flight time, the sampled flight and target
  track, stage and group transitions, final range, whether the seeker switched target, the motor
  roll, and the time-compression and physics-step bands it flew in.

An input without a result is not a test case. Scoring skips it.

Scoring replays each input with the motor multiplier that round flew
(`FlightTime.OfflineMotorScale`), not the 1.0 the estimator must assume. That removes the ±2% thrust
roll, which on a fast round is worth several seconds.

These rounds are excluded, because scoring them would be unfair, not just inaccurate:

- **no arrival**: the round never got there, so there is no flight time;
- **retargeted**: the seeker switched ships, so flight and estimate are to different targets;
- **shared input**: several rounds of one ammunition share one input, so the owner is ambiguous;
- **step changed in flight, capture predates `StepChanges`**: with no timeline, no single step
  reproduces the flight. A steady enlarged step is fine, since the lab replays that step.

Consider excluding by hand a round whose target manoeuvred hard after launch. `SolveInput` freezes
the target's velocity at launch, so no launch-time estimate could have predicted it.

## How it works

The lab compiles the mod's own simulation sources, not a copy, so it cannot drift from what ships.
It adds its own `Main` and small stubs for the services the solver touches: logging, two diagnostic
switches, a profiler counter, a clock. It calls the game's real thrust and drag helpers from
`Seapower-Scripts.dll`, as the mod does.

One substitution is unavoidable. Unity implements `Quaternion.Euler` and `Quaternion.RotateTowards`
as native engine calls, which throw `SecurityException` outside the player. `GameMath` routes both
through wrappers. The `AUTOTOT_OFFLINE` build swaps in managed versions; the shipped mod still calls
Unity. The `Quaternion` struct itself needs no substitute: its constructor, `normalized`, `Dot`,
`Angle` and vector rotation are plain managed code.

Because of that substitution, trust a sweep only once the lab reproduces the estimate the game logged
for the same round at 0.1 s. Check that first. It validates the substitutes and the reconstruction
together.

## The installed game branch

When it builds, the lab copies the installed game's `Seapower-Scripts.dll` and calls the game's
thrust and drag through it. A lab built while the public branch is installed replays public code.
Check before scoring:

    strings -n 6 bin/Release/net8.0/Seapower-Scripts.dll | grep -c '^EstimateShot$'

It prints 1 for the beta branch. `max-solo-error-below-1s.enrich.py` also reads the installed
ammunition files.
