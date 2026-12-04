# 1. Overview

[← index](00-index.md) · next: [Parameters & reflection](02-parameters.md)

`FlightTime.Estimate(unit, ammoId, target)` returns how many seconds a round needs to reach its target
if fired now. The whole time-on-target schedule rests on it: a biased estimate spreads the salvo. It
has to work for Mach-10 ballistic lofters, sea-skimmers, terminal-loft SAMs, and modded missiles.

## Design rule: no fitted constants

Every input is a game constant (`KU = 0.0076554087`, 67.200066 m per unit), an ammunition `.ini` field,
a game method called by reflection (`CalculateThrustOverTime`, `CalculateDrag`, `LoftCap`,
`SearchOptimalLoftAltitude`), or a bit-exact copy of one (`BuildAltitudeNodes`, ported because 0.9.0
needs Unity native buffers). A mechanism that fits only one missile is rejected.

## The estimation chain

```
Estimate
 ├─ KinematicRaw
 │   ├─ Tier 1: IntegratedEndTime        step integrator          (beta only)
 │   └─ Tier 2: MaxRangePreciseEndTime   the game's estimator     (both branches)
 └─ straight line at max speed           last resort              (both branches)
```

The first tier above 0.01 s wins; a tier returns −1 to pass. `EnsureSimLookup` picks the branch at
startup: `Missile.SimulateShotLinear` means public (the game's sim is accurate there, tier 2 leads),
`MissileSimulator.EstimateShot` means beta. On beta the game's estimator is about 30 s off on lofters,
because it fits a straight-line flyout with an idealised loft apex, not the curved lead pursuit the
round flies. Tier 3 equals the game's own on-screen TOT readout.

**Tier 1 declines** when: not beta; thrust (or drag, for kinematic ammo) did not bind; arrival speed is
below `MinVelocity × 1.1`; speed drops under 1 kn; `t` reaches `_maxFlightTime`; or anything throws.

## Return value and caching

- `0` means unknown, never an instant arrival.
- Results are cached per `(UnitId, AmmoFile, TargetId)` for 0.5 s real time (512 entries), declines
  included. The straight-line tier has its own cache.
- Every host must clear the caches on mission reset (AutoTOT: `Coordinator.Reset`).

## File map

| file | role |
|---|---|
| `Simulation/FlightTime.cs` | entry point, tiers, caches |
| `Simulation/FlightTime.Integrator.cs` | tier 1 setup |
| `Simulation/FlightTime.Solve.cs` | tier 1 step loop |
