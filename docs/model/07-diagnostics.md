# 7. Diagnostics

[← Accuracy](06-accuracy.md) · [index](00-index.md)

These traces print only with the mod's **`TraceFlightModel`** option (unless noted) and only for
missiles AutoTOT fired. Output goes to the BepInEx log with the prefix `[AutoTOT]`.

## 7.1 The lines

| line | content |
|---|---|
| `estimator` | always printed: worker threads or main thread, then `integrator ACTIVE` or `UNAVAILABLE` |
| `sim-init` | which reflection handles bound |
| `sim-launch` | per shot: launch pitch, initial phase, turn rate, loft altitude, descent angles, bearing error, range |
| `sim-track` | model state over time: speed, altitude, pitch, heading error, roll, drag, phase, distances |
| `stage-model` | model phase boundaries: `finalDist`, `termDist`, `diveStart`, `loftAlt` |
| `launch-rail` | every launcher transform, fixed or trainable, predicted launch angle, stage schedule, turn budget (`turn`, `launchTurn`, `gLimit`) |
| `track` | the **live** missile: speed, altitude, stage, distance |
| `stage-obs` | the live missile's stage changes, with distance, altitude and speed |
| `gap` | `actual` vs `simEst`, plus peak altitude and terminal speed. `SKIPPED, seeker switched` for a retargeted round |
| `gap-sub` | approximate gap for a retargeted round, against the ship it hit. Never used for accuracy figures |
| `impact` | (also with `VerboseLogging`) flight time, final range, `[RETARGETED -> ship]`, `to the hit` when recast |

- **`track` logs slant distance, `sim-track` flat distance.** `stage-obs` prints both. Mixing them up is
  the most common misreading.
- Compare `stage-obs` with `stage-model` for phase boundaries, and `sim-track` with `track` for the
  flight itself.
- `launchTurn` and `gLimit` print `none` for almost every round; then neither correction changed it.

## 7.2 Sampling cadence

`sim-track` and `track` share one schedule (`Diagnostics/TelemetryCadence.cs`), so samples line up:

| window | interval |
|---|---|
| t+0 to t+5 | 0.25 s (launch nose-over) |
| t+5 to t+20 | 1 s |
| after t+20 | 7 s (deliberately not a round number, to avoid aliasing with limit cycles) |

`launch-rail` prints from the planning path when a target is selected, and again when the rail moves
more than 2°.

## 7.3 Profiling

`Profiling` prints a report every 60 frames:

```
[AutoTOT Profiling] 60 frames: tick 243.7ms total, 4.062ms avg, WORST 26.99ms (release 4.33ms)
  frame 31.66ms avg (32 fps), worst 150.14ms => AutoTOT 8.50ms/frame = 26.8% (tick + UI)
  release staleness: 46 orders released, age of the flight estimate ... 7.57s avg, 17.68s worst
    -> FlightTime.Estimate: 185.9ms over 519 calls (8.65/frame)
       model: 132 sims, 574855 steps (4354 avg), setup 0.7ms + loop 238.7ms (...), 415us/1k steps
       tiers: integrator 132, maxRange 0, failed 0, integrator declined 0
```

- `WORST` matters for smoothness; averages hide the spike.
- `us/1k steps` is the number to compare between builds.
- `tiers: integrator N, maxRange 0` is a healthy beta run. `integrator 0` means the integrator never
  answered (public branch, or a broken binding).
- A climbing `async` queue depth during a salvo means raise `EstimatorThreads`.
- Measure with `TraceFlightModel` **off**: it adds about 12.5 ms per frame in a large salvo.
- `VerifySolve` re-runs every threaded sim on the main thread; `0 MISMATCHED` proves the threaded
  path. It doubles the work, so do not combine it with timing runs.

## 7.4 Submarine ascent model

`SubmarineAscent.cs` steps the game's vertical model to time the climb to launch depth:

```
ballast  -> clamp(err, ±_maxDepthChangeUsingTanks) at _ballastTankChangeRate
tgtPitch = normSpd · clamp(_maxPitchAngle · err, ±_maxPitchAngle · clamp01(2·depth))
pitch    -> tgtPitch at _pitchChangeRate
if (normSpd > 0.1 && |pitch| > 5)  ballast = 0          # the interlock
depth   += (ballast + vKnots · KU · sin(pitch)) · dt
```

- Ballast and planes never act together. A slow boat rises on ballast (0.055 ft/s², capped at 5 ft/s);
  a fast one on its planes and can go faster. That explains a 3× spread between hulls.
- The interlock resets ballast to zero, as the game does. Leaving it charged costs about 10%; with the
  reset, mean error over 13 manoeuvres is 1.4%.
- Arrival is the weapon's depth ceiling, where the launcher stops blocking, not the commanded depth
  25.4 ft above it.
- 5 s without progress returns "never", unless the vertical rate is still improving (a boat reversing a
  descent takes about 90 s).
- Independent of time compression (under 1% up to 1000x). Speed is held constant through the climb.

## 7.5 Solver captures and offline replay

With `TraceFlightModel` on, each coordinated round writes `.solveinput` (the exact solver input) and
`.result` (what it flew) to `BepInEx/AutoTOT-solve/`. `tools/lab` replays them
([`tools/lab/README.md`](../../tools/lab/README.md)).

| field | purpose |
|---|---|
| `InGameEstimate`, `InGameStep` | the mod's answer for this input; `autotot-lab parity` must match it to 0.0005 s |
| `WaypointLegs` | the route the mod built; the lab rebuilds it and warns on a mismatch |
| `GuardTrack` | every term of the game's pre-apex guard, sampled through the flight |

The lab compiles the current source, so a capture is only comparable with the build that made it.
