# 4. Speed

[← Trajectory](03-trajectory.md) · [index](00-index.md) · next: [The loop](05-loop.md)

The game has **two separate speed models**. `ApplyKinematics` picks one. The integrator branches the
same way.

## 4.1 Non-kinematic ammunition: `Kinematics == None`

The round does not integrate forces. It moves toward its stage's commanded speed at its own
acceleration and deceleration rates. Drag is never applied:

```
if vel > stageTgt:  vel −= min(decelPerStep, vel − stageTgt)
else if vel < stageTgt:  vel += min(thrust, stageTgt − vel)

decelPerStep = _deceleration · 9.81 · dt        # g → kn/s
```

The stage targets are `_maxLoftVelocityInKnots`, `_maxVelocityInKnots` and `_terminalVelocityInKnots`
([§3.3](03-trajectory.md#33-the-stage-model)). Most cruise missiles and sea-skimmers use this branch.

## 4.2 Kinematic ammunition: `ApplyKinematics = True`

Speed is thrust minus drag, **uncapped**:

```
vel += CalculateThrustOverTime(ap, isAir, t, dt)
vel −= CalculateDrag(alt, vel·KU, dt, −pitch, dragFactor, motorBurning,
                     targetAltArg, LiftFactor, MinVelocity, −pitchRate)
```

There is **no stage-speed clamp** here, on purpose. The live mover only applies the stage target in
its non-kinematic branch. The kinematic branch always adds thrust, with no cap (`Missile.cs:3151`; the
thrust local is the decompile's `num`). Real rounds often fly above their nominal maximum.

Both pitch and pitch rate are negated at the call. The model treats positive pitch as climbing, and
`CalculateDrag` uses the opposite sign.

## 4.3 `CalculateDrag` expanded

`CalculateDrag(alt, vel, dt, pitch, dragFactor, motorBurning, targetAlt, liftFactor, stallKn,
pitchRate)` returns the knots to **subtract** this step (`MissileSimulator.cs:2011-2033`):

```
ρ(h)     = (1 − 0.00163·h)^4.256, clamped ≥ 0     → reaches 0 at h ≈ 613.5 u
aero     = ρ(alt) · vel² · 0.2 · dt · dragFactor            # classic ½ρv², vel in u/s
stall (only when !motorBurning): induced term from (stallKn, pitch, pitchRate, vel)  # small
gravity  = 9.81 · sin(−pitch)                               # descending gains speed
lift     = 0                                                if motorBurning
           sqrt(|cos pitch|) · dragFactor · liftFactor · 9.81
           / max(ρ(targetAlt)/1.225, 0.001)                 otherwise

return aero + (lift + gravity) · 1.94384 · dt
```

The decompile names `aero`, `gravity` and `lift` as `num`, `num8` and `num9`. Use those names when
comparing against `MissileSimulator.cs`.

## 4.4 The vacuum brake

**The lift term does not depend on speed, and it grows without bound as `ρ(targetAlt) → 0`.** The
divisor floors at 0.001, so the term can grow about 800 times.

The live mover picks `targetAlt` by lock state (`Missile.cs:3170-3175`):

- while the seeker holds lock: the *target's* altitude. That is dense air (divisor ≈ 0.816), and the
  term is negligible.
- once lock drops: the missile's *own* altitude.

So a round coasting through near-vacuum without lock slows down hard. A model that ignores this
arrives far too fast.

`CurrentTarget` is null in one case only (`WeaponBase.cs:362`): the seeker is on, has no echo, and
the ammunition declares no `TargetMemory`. When mid-course correction allows launcher guidance, two
ranges matter:

- the seeker switches on when the **flat** range (flattened to the missile's height) falls inside
  `SeekerActiveRange`;
- it detects the target when the **3-D** range does.

The round brakes between those two moments. A round high above its target has a long window. A
sea-skimmer crosses both at once and never brakes. The integrator flies that window:

```
brakeRange   = !TargetMemory && launcher guidance ? SeekerActiveRange : none
inVacuumDive = brakeRange ? flatDist < brakeRange && slantDist > brakeRange : false
targetAltArg = inVacuumDive ? alt : predictedTarget.y
```

Captures that lack the seeker range use an older stand-in:
`phase == 2 && alt > 613.5 u && pitch < −40°`.

On `plan_yj-20`, this window plus the terminal line's look-ahead ([§3.3](03-trajectory.md)) puts the
model within 0.2 s of the recorded arrival. That holds for the apex the round flies most often. The
round's other apex comes from float noise in the game's climb and cannot be predicted.

**Worked example.** A Mach-10 lofter at 708 u (vacuum), pitch 59°, `dragFactor` 2.4, `liftFactor`
0.005. Lock has dropped, so `targetAlt` = 708 u, `ρ(708) = 0`, and the divisor is 0.001:

```
lift = sqrt(cos 59°) · 2.4 · 0.005 · 9.81 / 0.001
     = 0.718 · 2.4 · 0.005 · 9.81 / 0.001  ≈  84.5 m/s²
     · 1.94384                             ≈  164 kn/s
```

That matches the deceleration seen on a real flight. In dense air (`targetAlt` = 0, divisor 0.816)
the same term is about 0.2 kn/s.

## 4.5 Class taxonomy

Which mechanisms apply to a given round:

```
                  ┌─ Kinematics == None ──► NON-KINEMATIC
                  │                          speed  = stage-seek, no drag
   ammunition ────┤                          pitch  = stage model (+ nodes if TerminalLoft)
                  │                          turn   = MaxTurnRate (+60°/s if SupportsBanking)
                  │
                  └─ kinematic ─┬─ _terminalLoft ──► TERMINAL-LOFT
                                │                     altitude = AltitudeNodes (copy)
                                │                     speed    = thrust + drag
                                │                     no vacuum brake (loft below the density line)
                                │
                                ├─ lofting, loftAlt > 613.5 u ──► HIGH BALLISTIC LOFTER
                                │                     90° boost climb, steep dive at onsetDeg,
                                │                     thrust + drag, VACUUM BRAKE reachable
                                │
                                ├─ lofting, below the line ──► KINEMATIC LOFTER
                                │                     climbs its own _maxLoftAngle
                                │
                                └─ not lofting ──► GENERIC KINEMATIC
                                                      stage model, thrust + drag
```

Two gates are narrower than they look:

- **The 90° boost climb** is only for lofters above 613.5 u. A kinematic lofter inside the atmosphere
  flies its own `_maxLoftAngle`.
- **The vacuum brake** only matters for that same class. Below the density line, `ρ(alt)` stays high
  and the lift term stays small.
