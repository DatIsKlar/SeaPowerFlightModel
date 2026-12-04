# 7. Diagnostics

[← Accuracy](06-accuracy.md) · [index](00-index.md)

The lines below are research traces. They print only with the mod's **`TraceFlightModel`** option,
unless a row says otherwise. They are off in normal play because the per-frame telemetry causes disk
stutter. Output goes to the BepInEx log, prefixed `[AutoTOT]`.

Telemetry covers only missiles AutoTOT fired (`EngagementBoard.IsCoordinated`). Planning churn and
defensive SAM launches stay out of the log.

## 7.1 The lines

### Model side

| line | content |
|---|---|
| `estimator` | two lines, always printed. At game start: worker threads or main thread. At the first flight-time request (usually first mission load): `integrator ACTIVE`, or `UNAVAILABLE` with the reason |
| `sim-init` | which reflection handles resolved |
| `sim-launch` | one line per shot: `launchPitch`, `initPhase`, `turnRate`, `loftAlt`, `descentDeg`, `onsetDeg`, `bearingErr`, `range`, `iniPitch` (the `.ini` value, for comparison), `railAz` |
| `sim-track` | the model's own state: `t` / speed / altitude / pitch / `hdgErr` / `roll` / drag / phase / flat distance / slant |
| `stage-model` | the model's phase boundaries: `finalDist`, `termDist`, `diveStart`, `loftAlt`, `onsetDeg` |
| `launch-rail` | every candidate launcher transform (`gunObj` / `containerBase` / `mount`), the `fixedRail` verdict, the `predicted` launch angle, `railAz`, and the rotatable / joined / elevation-arc flags. Also the stage schedule (`loftHold`, `loftEntry`, `cruiseAlt`, `finalFlight`) and turn budget (`turn`, `launchTurn`, `gLimit`). A traced shot thus records what the model planned without re-reading the ini |

### Reality side

| line | content |
|---|---|
| `track` | the **live** missile's speed / altitude / stage / distance |
| `stage-obs` | the live missile's own flight-stage transitions, one line per change: `prev -> next`, sim time, flat and slant distance, altitude, speed |
| `gap` | the result: `simEst` vs `actual`, plus `peakAlt`, `realPeakSpd`, `termSpd` and `legacyEst`. Reads `SKIPPED, seeker switched` when the round hit a different ship than ordered; that difference measures formation geometry, not the estimator |
| `gap-sub` | the same measurement for a retargeted round, against the ship it actually hit. It is **approximate** and never goes in the accuracy table, hence the separate name. The substitute's launch-time position is back-projected from the impact, and the line prints how far it rewound and the resulting tolerance. Good to a few seconds |
| `impact` | for coordinated rounds, with `VerboseLogging` or `TraceFlightModel`: flight time, final range, and `[RETARGETED -> <ship>]` if the seeker switched ships. On a traced round the flight ends at the hit when the collision cast found it (marked `to the hit`). Otherwise it ends at the last frame the round was alive ([GAME-BEHAVIOUR.md §9](https://github.com/DatIsKlar/Sea-Power-Auto-Time-on-Target/blob/main/docs/GAME-BEHAVIOUR.md#9-a-missiles-recorded-flight-ends-a-frame-before-it-hits)) |

## 7.2 Sampling cadence

`sim-track` and `track` use the same three tiers, so the two series line up sample for sample. The
schedule is defined once, in `Diagnostics/TelemetryCadence.cs`, and both traces read it. Two copies
would drift apart the first time someone tuned one.

| window | interval | why |
|---|---|---|
| t+0 → t+5 | **0.25 s** | the launch nose-over takes ~2 s; 1 s sampling would catch only two samples |
| t+5 → t+20 | **1 s** | the launch phase, where fixed offsets are created |
| beyond t+20 | **7 s** | cruise |

Two choices here are deliberate:

- **Timestamps print to one decimal**, so sub-second samples line up across series. Rounding to whole
  seconds creates fake phase shifts on a fast speed ramp.
- **7 s is not a round number on purpose.** A sampler must not share a period with what it samples.
  A 15 s sampler once hit a 15.0 s limit cycle and showed a 10 km altitude oscillation as a constant
  altitude.

`launch-rail` is different. It reports launcher **geometry** only and needs no missile in flight, so
it prints from the *planning* path: selecting a target dumps every launcher on the ship. It is keyed
per (unit, ammunition) and prints again only when the rail **moves** more than 2°. A trainable mount's
slew to firing elevation takes a few lines. A fixed rail logs once.

## 7.3 Reading them together

**`stage-obs` against `stage-model`** checks phase boundaries. The model takes its boundaries from
`.ini` fields. `stage-obs` shows where the real missile changed stage. The real
`MaintainLoftAlt → Maintain{SeaSkimming,FinalFlightAlt}` distance is what `finalDist` should be. The
real `→ TerminalApproach` distance is what `diveStart` should be.

**`sim-track` against `track`** compares model and reality step by step.

> **`track` logs 3D slant distance. `sim-track` logs flat distance.** `stage-obs` prints both. On a
> missile 80 km up they differ a lot. Mixing up the two columns is the most common misreading of
> these logs.

## 7.4 Cost, and the `Profiling` switch

`Profiling` (separate from `VerboseLogging`) prints one report every 60 frames. It shows where the
mod's time goes. Use it instead of guessing; guesses have been wrong every time they were checked.

```
[AutoTOT Profiling] 60 frames: tick 243.7ms total, 4.062ms avg, WORST 26.99ms (release 4.33ms)
  frame 31.66ms avg (32 fps), worst 150.14ms => AutoTOT 8.50ms/frame = 26.8% (tick + UI)
  release staleness: 46 orders released, age of the flight estimate each one released against 7.57s avg, 17.68s worst (sim seconds)
  Diag ...: scan ... | engage-state ... | finalize ... | cleanup ... | retire ...
  Pending ... | Commit ... | Anchor ... (PredictAnchorImpact ...) | Release ...
    -> FlightTime.Estimate: 185.9ms over 519 calls (8.65/frame)
       hits: 411 calls, 0.0ms total @ 0.000ms avg
       misses: 108 calls, 185.9ms total @ 1.721ms avg
       ...
       model: 132 sims, 574855 steps (4354 avg), setup 0.7ms + loop 238.7ms (WALL time summed across main and worker threads, so it exceeds the frame budget it is measured beside), 415us/1k steps
       tiers: integrator 132, maxRange 0, failed 0, integrator declined 0
    -> UI (outside tick): ...
```

Reading notes:

- **Window totals come first, per-frame averages second.** Work arrives in rare bursts. A one-off
  1.8 ms sim averages to nothing per frame.
- **`WORST` is the number for smoothness.** A 60-frame average hides the one spike that drops a frame.
- **`UI (outside tick)` is separate** because the panel's estimates run in `OnGUI`, outside the tick.
  The frame-line percentage includes it. The tick figure does not.
- **`us/1k steps`** is the only figure you can compare between builds. Record it before and after any
  change to the integration loop.
- **`release staleness`** is the age of the flight estimate when an order fired. The per-frame sim cap
  saves frame time at the cost of freshness; this is that cost.
- **`TraceFlightModel` distorts all of this.** It runs extra integrator sims per missile, about
  12.5 ms per frame in a large salvo against 0.03 ms with it off. Measure performance with it **off**.
- **`async`** shows the worker pool: sims queued and completed, sims declined, and queue depth. Depth
  near zero means the pool keeps up. Depth that climbs during a salvo means raise `EstimatorThreads`.

## 7.5 Checking which estimator produced a number

Read the `estimator` lines before trusting a run. They always print, because both failure modes are
silent.

**Tier.** The integrator needs the beta `MissileSimulator` internals. On the public branch it finds
`Missile.SimulateShotLinear`, binds nothing, and declines every call. Every flight time then comes
from `MaxRangePrecise`. That is correct, and nothing in play shows it: the mod still coordinates,
only less precisely. `estimator: integrator UNAVAILABLE` prints whatever the verbose setting, so a
performance run (verbose off) still shows it.

**Threading.** `EstimatorThreads = 0` and async mode give the same flight times. Without the marker, a
log cannot tell which one ran.

`tiers:` on the profiling line confirms the tier. `integrator N, maxRange 0` is a healthy beta run.
`integrator 0`, with everything in `maxRange` and a matching `integrator declined` count, means the
integrator answered nothing.

`VerifySolve` checks the threaded path directly. It re-runs every threaded sim on the main thread and
compares the bits. `verify N checked, 0 MISMATCHED` proves the snapshot carries every value the loop
reads. It doubles the sim work, so use it in correctness runs, never in timing runs.

## 7.6 Submarine ascent model

`SubmarineAscent.cs` steps the game's own vertical model to predict how long a submarine takes to
reach launch depth. The game drives depth with two mechanisms that never run together. Which one is
active changes the answer several times over:

```
err       = targetDepth - depth                              // unity units, + = go deeper
ballTgt   = clamp(err, +/-_maxDepthChangeUsingTanks)
ballast  -> ballTgt at _ballastTankChangeRate per second
normSpd   = |vKnots| / _maxForwardVelocitySubmergedInKnots
depthFac  = clamp01(2 * depth)
tgtPitch  = normSpd * clamp(_maxPitchAngle * err, +/-_maxPitchAngle * depthFac)
pitch    -> tgtPitch at _pitchChangeRate per second
if (normSpd > 0.1 && |pitch| > 5)  ballast = 0              // THE INTERLOCK
depth    += (ballast + vKnots * KnotsToUnity * sin(pitch)) * dt
```

`applyDepth` does not apply the pitch term. The boat moves along its local forward vector
(`Submarine.cs:704`, `TransformDirection` then `Translate` in world space), so a pitched hull already
moves vertically. `applyDepth` then reads the new y and adds only the ballast change. Both effects
add up, so both are in the step above.

### Measurements

Two real ascents, both hulls with the same parameters:

- **Echo II, slow, 170 to 75 ft.** Below the interlock speed, so ballast alone. Closed form
  `sqrt(2d/a)` with `a = 0.055 ft/s^2` gives 58.7 s; observed ~56 s.
- **Oscar, under way, 350 to 75 ft.** Ballast alone covers 86 of the 275 ft. The observed 6.1 ft/s
  peak is above the 5 ft/s ballast cap. So the interlock had zeroed ballast, and the boat climbed on
  its planes.

No single rate constant fits both. This model does. The 3x difference is two regimes, not noise.

### The interlock

The interlock zeroes the ballast **state**, not just this step's ballast, as the game does
(`_currentDepthChangeUsingTanks = 0f`). After the interlock, ballast must ramp up again from zero at
`_ballastTankChangeRate`. On a deep run that ramp is a minute of the approach.

Getting this wrong costs about 10% of the total. If the state keeps charging in the background,
ballast comes back at its full 5 ft/s the moment pitch drops below the threshold near the target, and
the boat arrives too early. Across 13 real manoeuvres, this one behaviour takes mean error from 4.5%
to 1.4%.

### Time compression

The answer does not depend on time compression. The game uses the same equations at every
compression and only grows its step
(`fixedDeltaTime = Time.fixedDeltaTime * TimeCompression / _physicsTimeScaleCap`, `GameTime.cs`). At
large steps it adds anti-overshoot clamps.

Both ramps are linear in time, so a coarse Euler step integrates them exactly. Only `sin(pitch)` is
nonlinear, and it changes slowly. Run at the game's own step sizes, the answer moves under 0.2% up to
300x and under 1% at 1000x. Both are inside the 1.4% validation error.

### Arrival is the launch gate, not the commanded depth

The launcher commands the boat to `-_maxDepthUnity + 0.115`: 25.4 ft above the weapon's ceiling, so
75 ft for a 100 ft ceiling. But it allows the launch as soon as the boat reaches the ceiling itself
(`WeaponSystemLauncher.cs:414-419`; `SubmarineFacts.LaunchBlocked` uses the same test).

The model steers toward the commanded depth, because that shapes the ascent. It stops at whichever
depth comes first: the commanded depth or `GateDepthU`, when the caller passes it.

The two ascents above were timed to 75 ft, so they test the steering law. The launch delay needs time
to the ceiling. For the Echo II run (ballast only), this loop gives 49.9 s to the 100 ft ceiling and
58.3 s to 75 ft. Check against the `envelope-residual` lines of a submarine run.

### No-progress bail

A boat that makes no progress for 5 s returns "never". It only counts as no progress if the
vertical rate is not improving either. A boat ordered to fire while still sinking on its tanks moves
the wrong way until the tanks reverse: about 90 s from a 5 ft/s descent at 0.055 ft/s^2. Without the
rate check, that ascent would read as "never" and the launch delay as zero.

### Known limit

Speed is held constant for the whole ascent. If the boat is ordered to a new speed mid-climb, the
prediction drifts and nothing detects it.

## 7.7 Reading `turn`, `launchTurn` and `gLimit`

`turn` is the ammunition's `MaxTurnRate`. The other two are the corrections that can change it.
Both print `none` for almost every round:

- `launchTurn`: the ToBearing floor from `LaunchTurnRate`, or `none` when the ini leaves the default.
  Three shipped ammunition set it, including `usn_rgm-84a`.
- `gLimit`: the speed where the G-derate STARTS cutting the rate, or `none` when no limit applies.
  Compare it with the speeds on the shot's `sim-track` lines. If `gLimit` is above every speed the
  round reached, the derate never fired. No anti-ship missile reaches its own limit.

If both print `none`, neither correction affected the shot. Any residual has another cause.

## 7.8 Solver captures and offline replay

With `TraceFlightModel` on, every coordinated round writes two files to `BepInEx/AutoTOT-solve/`:

- `.solveinput`: the exact input its estimate was solved from;
- `.result`: what the round actually flew, written when it ends.

`tools/lab` replays the input with the mod's own simulation source, outside the game, and scores it
against the result ([`tools/lab/README.md`](../../tools/lab/README.md)).

Three records in a `rich-flight-v3` capture keep that replay honest:

| field | what it pins down |
|---|---|
| `InGameEstimate`, `InGameStep` | what the mod's step loop returned for this input, and the step it used. `autotot-lab parity` replays the input and must match to 0.0005 s. Always check parity against this field, not `EstAtLaunch`: that one falls back to lower tiers when the integrator declines |
| `WaypointLegs` | the non-kinematic route the mod built (§3.4). The lab rebuilds it from the raw ammunition fields and warns on any difference |
| `GuardTrack` (in the `.result`) | every term of the game's pre-apex guard from launch on: waypoint, desired and future points, progress, the three tests and the result. Sampled every 0.5 s to t+120, every 5 s after, and on both sides of any change. Field order is in `GuardTrackFields` |

The lab compiles the current source. A capture from an older build is only comparable with that
build.
