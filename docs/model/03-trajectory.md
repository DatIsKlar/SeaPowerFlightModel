# 3. Trajectory

[← Parameters](02-parameters.md) · [index](00-index.md) · next: [Speed](04-speed.md)

The game flies missiles with a guidance state machine, not proportional navigation:
Launch → ToBearing → loft / sea-skim / final flight → TerminalApproach. Each stage commands an altitude
and a speed, and the airframe turns toward it at a finite rate. The integrator copies that machine.

## 3.1 Launch geometry

A round leaves pointing where its rail points, holds that for `_initialFlightPhaseDuration`, then turns.

- **Which launcher:** the one whose horizontal rail direction is closest to the target bearing (ships
  can carry mounts 180° apart). Vertical rails are skipped.
- **Elevation:** `asin(rail.forward.y)` from `_containers[i]._gunObject` (or `_containerBaseObject`),
  floored at 0°. A trainable mount's current transform is ignored; the model recomputes the game's aim
  instead (`alignToTarget:1360-1377`). A VLS cell cannot train, so it stays vertical.
- **Heading:** a fixed rail fires along its own bearing, holds it for the initial phase, then turns.
  A vertical cell starts on the ship's heading. A trainable mount aims first and has no launch turn.

### One turn budget for pitch and heading

Both game movers spend one rotation budget on pitch and yaw together, so a round that must do both is
slower. The model rotates one carried attitude:

```
att  = RotateTowards(att, Euler(-targetPitch, yaw(targetHeading)), turnRate · dt)
pitch, heading = read back off att · forward
```

Carrying `att` between steps matters: yaw on a nose-up airframe is mostly roll, which costs budget too.
90° of pitch plus 90° of heading error is 120° of rotation, not 90°.

In TerminalApproach, when `TerminalVerticalTurnRate` differs from the turn rate by more than 1°/s, the
game turns pitch and yaw separately; the model does the same once the flight is older than the terminal
delay. Six of 446 shipped ammunition declare such a rate.

## 3.2 The turn rate

```
rate = MaxTurnRate                                      # 5°/s if unset
if knots > gThreshold:  rate *= gThreshold / knots      # G-limit
override = inToBearing && LaunchTurnRate > rate
if override:  rate = LaunchTurnRate                     # ToBearing floor
else if nonKinematic && SupportsBanking:  rate += 60    # banking roll budget
pitchDeg = MoveTowards(prevPitch, targetPitch, rate · dt)
```

- **Finite rate → loft overshoot.** A round levelling off at loft altitude is still near +90° and keeps
  climbing while it noses over. Instant levelling peaks hundreds of units low.
- **Banking (+60°/s):** `performToTargetRoll` adds a second rotation per tick, which lands on pitch
  after a vertical launch. Without it such rounds nose over 3× too slowly. Under a ToBearing override
  the mover splits the rotation and pitch turns at the override rate (`plan_yj-18a`: exactly 50°/s).
- **G-limit:** load is linear in speed, so there is one threshold speed, solved at setup. No anti-ship
  missile reaches it (none declares `MaxTurnG`). 57 SAMs and AAMs do.
- **LaunchTurnRate:** set by `usn_rgm-84a` (40°/s), `wp_sa-n-6`, `wp_sa-n-9`, and 38 of 106 Workshop
  missiles. Without it Harpoon A turns too slowly and arrives late.

## 3.3 The stage model

| phase | when | altitude | speed |
|---|---|---|---|
| 0: loft | lofting, launched beyond `loftEntryDist`, beyond `finalDist` | `loftAlt` (`LoftCap`) | `_maxLoftVelocityInKnots` |
| 1: cruise | within `finalDist` | `cruiseAlt`, or `finalFlightAlt` inside `finalFlightDist` | `_maxVelocityInKnots` (loft speed outside `loftSpeedHoldDist`) |
| 2: terminal | within `diveStart` | `termAlt` | `_terminalVelocityInKnots` |

```
toSkim    = _loftToSkim && _seaSkimmingStartDistToTargetUnity > 0
finalDist = toSkim ? _seaSkimmingStartDistToTargetUnity : _finalFlightPhaseDistToTargetUnity
```

Rules the game imposes:

- **Lofting depends on launch range.** A round only lofts if launched outside the sea-skimming boundary
  (`Missile.cs:641`); `_loftToSkim` only decides what a lofted round does at the boundary. Without this,
  `ss-n-12` and `ss-n-19` at mid range climb to 44,000+ ft while the real rounds sea-skim (+11.6 s, −4.8 s).
- **Two cruise altitudes.** `SeaSkimmingAlt` outside `FinalFlightPhaseDistToTarget`, `FinalFlightPhaseAlt`
  inside. Usually equal; an `ss-n-3b` at 91 km flies 1,312 ft, not 13,200 ft (−4.4 s otherwise).
- **Loft speed can outlast loft altitude.** `RequiresTargetToProceed` rounds keep loft speed until the
  seeker activates (`Missile.cs:413`). Only the two SS-N-3 variants; worth 51 to 72 s.
- **Launch and ToBearing** always command `_maxVelocityInKnots`.
- **Descent angle** is `_finalFlightPhaseMaxAngle` only if a final-flight leg exists, else
  `_seaSkimmingMaxDescentAngle` (`usn_agm-84d`: 45°, not 30°; 2.7 s).

### Terminal onset

```
termDist        = max(_terminalApproachDist − _maxVelocityInKnots · KU · _searchForTargetsTime, 0)
descentGeomDist = (alt − termAlt) / tan(max(descentOnsetDeg, 5°))
diveStart       = max(termDist, descentGeomDist)
```

- `_searchForTargetsTime` delays the switch: the seeker must hold an echo that long first.
- A kinematic round with a Linear terminal leg holds height to `termDist`, then steers at the 1.5 s point
  on the line to the terminal height. It starts down about 1.5 s early, when the look-ahead crosses the
  boundary.
- **Distances are to the missile's aim point**, not the ship (`Missile.cs:374-376`; GAME-BEHAVIOUR.md
  §6). The loop computes the same lead intercept (`FlightTime.Lead.cs`). Once inside `termDist`, the
  round stays in phase 2.

## 3.4 The pitch command

### Cruise missiles follow their waypoint route

A non-kinematic round against a surface target flies the route `Missile.CreateWaypointConfigs`
builds (`FlightTime.BuildNonKinLegs`):

| leg | ends at | height | limit |
|---|---|---|---|
| loft | `_seaSkimmingStartDistToTarget` | `_maxLoftAlt` | `_maxLoftAngle` / `_finalFlightPhaseMaxAngle` |
| sea-skimming | `_finalFlightPhaseDistToTarget` | `_seaSkimmingAlt` | `_seaSkimmingMaxDescentAngle` |
| final flight | `_terminalApproachDist` | `_finalFlightPhaseAlt` | `_finalFlightPhaseMaxAngle` |
| terminal approach | `_terminalDiveDistance` | `_terminalAlt` | none |
| terminal dive | the target | target height, Linear | none |

Legs already passed at launch are dropped. A group leader flies `_groupLeaderAlt` late in the flight
and keeps only the final leg after handing off its group.

It steers at a look-ahead point (`Waypoint.CalculatePointAtTime`):

```
fraction    = min(flatV · T / (flatDist − leg.EndDist), 1)     T = 1.5 s (steer), 8 s (guard)
lead        = flatDist · fraction
targetPitch = atan2(height − alt, lead)                        # height clamped to the leg's angle
```

The lead grows near each boundary, so the round flattens before it. A look-ahead past a boundary
continues on the next leg. The pre-apex guard (`Missile.cs:2559-2581`) levels the round when it cannot
shed its pitch before the 8 s point.

### Everything else: bang-bang, then proportional

```
if altitude error changed sign:  altLatched = true       # reached the stage altitude

if altLatched:  targetPitch = clamp(atan2(altErr, look), −diveDeg, climbDeg)
elif altErr >  0.5:  targetPitch =  climbDeg
elif altErr < −0.5:  targetPitch = −diveDeg
```

Full climb until arrival (the real behaviour), then proportional hold (bang-bang would oscillate and
waste speed). The latch resets each phase. The climb angle is `_maxLoftAngle`, except a kinematic lofter
above 613.5 u (where air density reaches zero) climbs at 90° and dives at `descentOnsetDeg`.

During the initial phase the command is the launch elevation.

## 3.5 Kinematic lofters

Kinematic rounds fly `Waypoint.KappaLoft`. The model ports the live curve
(`GetOrComputeLoftParams`, `BallisticHeightAt`): it starts where the round is when its initial phase
ends, ends on the line to the target at the leg's end distance, and has no `_maxLoftAngle` clamp.
`BuildAltitudeNodes` (the game's sampled version, copied in `FlightTime.AltitudeNodes`) is the fallback,
followed one look-ahead ahead. Without nodes, the round glides down from loft altitude at up to
`descentDeg`.
