# 4. Speed

[← Trajectory](03-trajectory.md) · [index](00-index.md) · next: [The loop](05-loop.md)

`ApplyKinematics` picks one of two speed models, and the integrator does the same.

## 4.1 Non-kinematic (`Kinematics == None`)

No forces. Speed moves toward the stage's commanded speed ([§3.3](03-trajectory.md#33-the-stage-model))
at the ammunition's own rates. Most cruise missiles and sea-skimmers.

```
if vel > stageTgt:  vel −= min(_deceleration · 9.81 · dt, vel − stageTgt)
else:               vel += min(thrust, stageTgt − vel)
```

## 4.2 Kinematic

Thrust minus drag, with no speed cap (the game has none either; `Missile.cs:3151`):

```
vel += CalculateThrustOverTime(ap, isAir, t, dt)
vel −= CalculateDrag(alt, vel·KU, dt, −pitch, dragFactor, motorBurning,
                     targetAltArg, LiftFactor, MinVelocity, −pitchRate)
```

Pitch and pitch rate are negated because `CalculateDrag` uses the opposite sign convention.

## 4.3 `CalculateDrag`

Returns the knots to subtract this step (`MissileSimulator.cs:2011-2033`):

```
ρ(h)     = (1 − 0.00163·h)^4.256, ≥ 0                   # zero at h ≈ 613.5 u
aero     = ρ(alt) · vel² · 0.2 · dt · dragFactor
gravity  = 9.81 · sin(−pitch)
lift     = 0                                             if motorBurning
           sqrt(|cos pitch|) · dragFactor · liftFactor · 9.81
           / max(ρ(targetAlt)/1.225, 0.001)              otherwise
return aero + (lift + gravity) · 1.94384 · dt            # plus a small stall term when coasting
```

(The decompile calls `aero`, `gravity`, `lift` `num`, `num8`, `num9`.)

## 4.4 The vacuum brake

The lift term ignores speed and grows up to 800× as `ρ(targetAlt)` reaches zero. The mover passes the
**target's** altitude while the seeker holds a target, and the **round's own** altitude when
`CurrentTarget` is null (`Missile.cs:3170-3175`). In near-vacuum that is a hard brake: 164 kn/s for a
Mach-10 lofter at 708 u, versus 0.2 kn/s in dense air.

`CurrentTarget` is null only when the seeker is on, has no echo, and the ammunition has no
`TargetMemory` (`WeaponBase.cs:362`). The seeker switches on at a flat range and detects at a 3-D
range, so a round high above its target brakes in between:

```
brakeRange   = !TargetMemory && launcher guidance ? SeekerActiveRange : none
inVacuumDive = flatDist < brakeRange && slantDist > brakeRange
targetAltArg = inVacuumDive ? alt : predictedTarget.y
```

Old captures without the seeker range use `phase 2 && alt > 613.5 u && pitch < −40°` instead. On
`plan_yj-20` the window puts the model within 0.2 s of its usual flight.

## 4.5 Which mechanisms apply

| class | speed | climb | vacuum brake |
|---|---|---|---|
| non-kinematic | stage-seek | stage model (+60°/s if `SupportsBanking`) | no |
| kinematic, terminal loft | thrust − drag | KappaLoft curve | no |
| kinematic lofter above 613.5 u | thrust − drag | 90° boost, steep dive | yes |
| kinematic lofter below 613.5 u | thrust − drag | own `_maxLoftAngle` | negligible |
| kinematic, not lofting | thrust − drag | stage model | negligible |
