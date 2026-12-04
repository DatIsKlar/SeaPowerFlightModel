# 1. Overview

[← index](00-index.md) · next: [Parameters & reflection](02-parameters.md)

## What the model is for

`FlightTime.Estimate(unit, ammoId, target)` returns **how many seconds a round takes to reach its
target if fired now.** Time-on-target coordination rests on that number. The schedule anchors on the
slowest weapon and delays every other launch so all rounds converge. A biased estimate spreads the
salvo, and the first hit wastes the rest.

The estimate has to work for weapons with nothing in common:

- a Mach-10 ballistic lofter that climbs out of the atmosphere
- a sea-skimmer holding 0.2 u for eight minutes
- a SAM flying a concave terminal-loft profile
- modded missiles the mod has never seen

## Design rule: no fitted constants

The model holds no per-missile constants. Every input is one of these:

- **A game constant.** Examples: the knots-to-Unity-units factor `KU = 0.0076554087`, 67.200066 m per
  Unity unit, and the ~613.5 u altitude where the game's air density reaches zero.
- **A field from the ammunition `.ini`**, read off `AmmunitionParameters`: `_maxVelocityInKnots`,
  `_maxLoftAngle`, `_terminalApproachDist`, `_terminalLoft` and others.
- **A game method called through reflection**: `CalculateThrustOverTime`, `CalculateDrag`, `LoftCap`,
  `SearchOptimalLoftAltitude`.
- **A copy of a game method** the mod cannot call. `BuildAltitudeNodes` needs Unity native buffers
  since game 0.9.0, so it is ported in `Simulation/FlightTime.AltitudeNodes.cs`. The port is checked
  bit for bit against the game by the lab's `nodecheck` and the live test runner's `NodeSweep`.

A mechanism that fits only one missile is rejected. Each one must cover a whole physical class, and
that is what lets the model handle modded ammunition. The one heuristic is the −40° lock-drop proxy
for the vacuum brake ([§4](04-speed.md)). It only applies to captures that lack the seeker range, and
it also describes a class (steep diving flight after burnout), not one round.

## The estimation chain

`Estimate` looks up the round's `AmmunitionParameters` and calls `KinematicRaw`. That tries each tier
in order. The first tier to return more than `MinValidSeconds` (0.01 s) wins.

```
Estimate
 ├─ KinematicRaw
 │   ├─ Tier 1: IntegratedEndTime        grounded step integrator     (beta only)
 │   └─ Tier 2: MaxRangePreciseEndTime   the game's own estimator     (both branches)
 └─ straight-line at max speed           last resort                  (both branches)
```

A tier returns −1 when it has no trustworthy number: a missing reflection handle, a target out of
range, a stalled missile. The next tier then takes the shot. A broken tier passes the shot on instead
of corrupting it.

### Branch behaviour

The two Sea Power branches expose different shot-simulation APIs. `FlightTime.EnsureSimLookup` checks
at startup. If `Missile.SimulateShotLinear` exists, the session is public. If not, it resolves
`MissileSimulator.EstimateShot`, marks the session as beta, and resolves the integrator's reflection
handles.

| tier | public branch | beta branch |
|---|---|---|
| 1: grounded integrator | off (`_simIsBeta` false) | **primary** |
| 2: game estimator | **primary**: `MaxRangePrecise` runs the game's `SimulateShotLinear` | last resort |
| 3: straight line | last resort | last resort |

On public, the game's own simulator is accurate and the mod uses it. On beta, the built-in
`EstimateShot` is about 30 s off on lofting missiles. That error is why the integrator exists.

The Chebyshev fit is not the cause. `EstimateShot` fits flat distance against time
(`FitChebyshev(profile.FlatDistAt, 0, EndTime)`, degree 12 over 33 nodes) and reads intercept speed
straight off the profile. There is no speed fit to smear. The error comes from the flyout the fit is
taken over. Likely causes, most suspect first:

1. `SearchOptimalLoftAltitude` picks the loft apex that maximises chase range, including a comfort
   snap. That is not the arc the round actually flies.
2. The flyout is a straight line to a fixed aim point. The real round flies curved lead pursuit.
3. `BuildFlyout` freezes air density per segment and uses `cos^2(pitch)`. The live mover's drag uses
   `LiftLoadFactor^2`.
4. Where the distance curve is shallow, a small error in distance becomes a large error in time.

Tier 3 matches the game's own on-screen TOT readout. That readout is
`TargetRange / FiringWeapon.MaxVelocity` (`TimeOnTargetCalculation.cs:87`): a straight line at max
speed.

## When tier 1 declines

The integrator returns −1 and tier 2 takes the shot when:

| condition | reason |
|---|---|
| session is not beta | the game's own sim is better |
| thrust handle missing (or drag, for kinematic ammo) | cannot call the game's physics |
| arrival speed below `MinVelocity × 1.1` | the round would stall short |
| speed drops below 1 kn mid-flight | stalled |
| `t` reaches `_maxFlightTime` before intercept | out of range |
| any exception | fails soft; logged only when verbose |

## Return value and caching

- **`0` means unknown**, not an instant arrival. Callers treat any value at or below
  `MinValidSeconds` as unavailable.
- Results are cached per `(UnitId, AmmoFile, TargetId)` for 0.5 s of real time. The cache holds 512
  entries and evicts expired ones first. Without it, the per-frame release gate would run a full
  simulation every frame.
- Declined and negative results are cached too, so a dead tier is not retried inside the window.
- The straight-line fallback has its **own** cache. A cached fallback can never pass as a kinematic
  result.
- All caches clear on mission reset. AutoTOT does this in `Coordinator.Reset`, and every host mod must
  do the same (see the README).

## File map

| file | role |
|---|---|
| `Simulation/FlightTime.cs` | entry point, tier chain, caching, reflection lookup |
| `Simulation/FlightTime.Integrator.cs` | tier 1, the integrator |
| AutoTOT's `Diagnostics/LaunchDiagnostics.cs` | watches real flights for comparison |
