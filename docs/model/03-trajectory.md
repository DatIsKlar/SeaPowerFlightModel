# 3. Trajectory

[← Parameters](02-parameters.md) · [index](00-index.md) · next: [Speed](04-speed.md)

The game does not fly missiles with proportional navigation. It runs a **guidance state machine**:
Launch → ToBearing → MaintainLoftAlt / SeaSkimming / FinalFlightAlt → TerminalApproach. Each stage
commands an altitude and a speed. The airframe turns toward that command at a finite rate.

The integrator copies that state machine. Trajectory shape is the only part modelled by hand. The
rest is the game's own physics ([§4](04-speed.md)).

## 3.1 Launch geometry

A missile leaves the rail pointing where the rail points, not at the target. It holds that attitude
for `_initialFlightPhaseDuration`, then turns. The model reads both pitch and heading from the
launcher's transform, not from any `.ini` field.

### Choosing the launcher

A ship can carry several launchers for the same ammunition, including pairs mounted 180° apart (one
to port, one to starboard). The round comes off the launcher that bears on the target. The model
checks every launcher with that ammunition and picks the rail whose horizontal direction is closest
to the target bearing. Vertical rails are skipped, since they have no bearing. Picking any other
launcher would add a false turn of about 180°.

### Elevation

The rail's attitude comes from `_containers[i]._gunObject.transform`, the object the game elevates
(`WeaponSystem.alignToTarget:1379-1381`). When containers are joined, the model uses
`_containerBaseObject` instead. Elevation is `asin(forward.y)`, floored at 0°:

```
launchPitch = max( asin(rail.forward.y) · rad2deg , 0 )
```

`launchPitch >= 0` means the launch attitude is known. −1 means unknown, and the model steers at the
target from t = 0.

Fixed rails and trainable mounts are handled differently. A trainable mount's *current* transform is
wherever it happens to be parked, so it is never read as a launch attitude.

| launcher | launch elevation |
|---|---|
| **fixed** (`!_isMountRotatable && !_areContainersRotatable`) | the rail as built: `clamp(asin(forward.y), 0, 90)` |
| **trainable** | the game's aim, recomputed: elevation to the target (or `_fixVerticalLaunchAngle` where the launcher uses a fixed angle), plus `_additionalFixVerticalLaunchAngle`, minus the mount's own pitch, clamped to the elevation arc (`alignToTarget:1360-1377`) |

Vertical launch needs no special case. A VLS cell cannot train, so `alignToTarget` returns at once
and the cell stays vertical.

### Heading

A launcher that cannot train fires **along its own bearing**. On an off-bearing shot the round flies
the wrong way for its whole initial phase, then has to turn. A model that steers at the target from
t = 0 never pays that cost.

So for a fixed, non-vertical rail the model keeps a heading vector. It starts on the rail's bearing,
holds for `_initialFlightPhaseDuration`, then turns toward the target at the turn rate:

```
if launchHeading is set:
    if t >= initialPhaseDur:
        launchHeading = RotateTowards(launchHeading, horizDir, turnRate · dt)
    horizDir = launchHeading
```

### A vertical cell inherits the ship's heading

A vertical rail has no bearing. The round still leaves the cell facing the **ship's** heading and
must turn onto the target before it closes. A vertical round fired abeam runs ToBearing to its full
10 s cap.

For a vertical rail the model seeds the heading from the ship's forward vector. The hold-then-turn
logic is the same:

```
launchHeading = rail is vertical ? horizontal(ship.forward)
                                 : horizontal(rail.forward)
```

This has no effect when the launcher is already on bearing. Trainable mounts aim before firing, so
they have no launch turn.

### Pitch and heading share one turn budget

The game does not limit pitch and yaw separately. Non-kinematic ammunition turns the airframe with a
single `Quaternion.RotateTowards` for pitch, yaw and roll together
(`WeaponBase.setCourseTowardsPositionLegacy`). Kinematic ammunition also spends one budget: one
`Vector3.RotateTowards` against a surface target, one `Quaternion.AngleAxis` cone rotation against an
air target (`WeaponBase.setCourseTowardsPosition`). Yaw and pitch draw on the same degrees per
second. A round that must do both finishes later than one that does either alone.

The model does the same for both classes:

```
att  = RotateTowards(att, Euler(-targetPitch, yaw(targetHeading)), turnRate · dt)
pitch, heading = read back off att · forward
```

**The attitude carries over from step to step.** That is what makes the coupling work. Yawing a
nose-up airframe is mostly roll, and roll costs turn budget too. If the model rebuilt the attitude
from pitch and heading each step, it would drop that roll and refund the budget. The result would
match independent limiting. The target orientation has no roll, so any roll the turn builds up
fades as the round settles on its bearing.

The effect is largest when the turn is slow and both axes are loaded. Going from 90° pitch and 90°
heading error to level flight on bearing is 120° of rotation, not 90°. At 10°/s that is 12 s of
turning, not 9 s.

With no heading error, the quaternion angle equals the pitch change. The coupling then reduces to the
plain pitch slew and changes nothing.

The kinematic path levels the airframe in a separate call and keeps roll out of the budget. The
model's attitude has no roll of its own, so it matches there too.

In TerminalApproach the game splits the budget into separate yaw and pitch rates when the
ammunition's `TerminalVerticalTurnRate` differs from the turn rate by more than 1°/s. The turn rate
here is the raw `MaxTurnRate` on the legacy path and the derated rate on the kinematic path. The
model does the same for the whole stage, once the flight is older than the terminal delay. That
delay is `TerminalDelay`, or, when unset, 0.8 of the time to fly `MinLaunchRange` at `MaxVelocity`.
Six of 446 shipped ammunition declare such a rate.

## 3.2 The turn-rate budget

Pitch turns toward its command at `_maxTurnRateDegrees` (5°/s when unset):

```
pitchDeg = MoveTowards(prevPitch, targetPitch, turnRate · dt)
```

This finite rate causes the **loft overshoot**. A missile told to level off at its loft altitude is
still near +90° pitch when it gets there. It needs several seconds to nose over and keeps climbing
the whole time. A model that levels off instantly peaks hundreds of Unity units too low.

### Banking adds a second budget

A **non-kinematic** missile with `_supportsBanking` gets a *second* rotation call every physics tick.
First `setCourseTowardsPositionLegacy` rotates at `_maxTurnRateDegrees`. Then `performToTargetRoll`
rotates again at a hardcoded 60°/s (`WeaponBase.performToTargetRoll`).

That second call writes a locally read Euler angle into the *world* rotation. Near vertical this is
gimbal-degenerate, so after a vertical launch most of its budget goes into **pitch**, not roll.

```
if nonKinematic && ap._supportsBanking:
    turnRate += 60
```

Without the addend, such a round noses over about three times too slowly.

The addend applies only when the mover does one combined rotation. When the rate in force differs
from `MaxTurnRate` by more than 1°/s, `setCourseTowardsPositionLegacy` rotates roll, yaw and pitch in
three separate calls. Pitch then turns at its own rate, and the roll call aims at the pitch the round
already has. A ToBearing launch-rate override is one such case: `plan_yj-18a` noses over at exactly
its 50°/s `LaunchTurnRate` during ToBearing, not at 110°/s. So the model drops the addend while the
override is active (next section).

### Two corrections to the base rate

The mover does not use `MaxTurnRate` as written. It first derates it for the G-limit. Then, during
ToBearing, it raises it to the launch turn rate. Only then does it pick a rotation path.

The model applies both in the same order, every step. It adds the banking addend last, because the
roll call runs at a hardcoded rate that the G-limit does not touch:

```
rate = MaxTurnRate
if knots > gThreshold:  rate *= gThreshold / knots
override = inToBearing && LaunchTurnRate > rate
if override:  rate = LaunchTurnRate
if not override:  rate += bankingRollAddend      # the three-rotation branch gives pitch its own rate
```

**The G-limit.** The mover turns the commanded rate into a load at the round's *current* speed. It
cuts the rate when that load exceeds `MaxTurnG`:

```
v      = 0.514444 · knots
radius = v · (360 / rate) / 2π
g      = v² / (radius · 9.8)
if g > MaxTurnG: rate *= MaxTurnG / g
```

Substituting the radius gives `g = v · rate · 2π / (360 · 9.8)`. That is linear in speed, so the load
hits the limit at exactly one speed. The model solves for that speed once at setup. Each step is then
a single compare. Above that speed the rate is `rate · threshold / knots`.

No anti-ship missile in the game hits this limit. None declares `MaxTurnG`, so all take the 200 g
default, and the fastest reaches 14.2 g. SAMs and AAMs do hit it: 82 shipped ammunition declare a
limit (25 g is the most common), and 57 exceed it at their own maximum speed. The lowest ratio is
0.26x on `usn_rim-2f`.

**The launch turn rate.** During ToBearing the mover raises the rate to `LaunchTurnRate` if the ini
sets it higher than the current rate. The default is -1. Three shipped ammunition set it:

| ammo | `LaunchTurnRate` | `MaxTurnRate` |
|---|---|---|
| `usn_rgm-84a` | 40°/s | 15°/s |
| `wp_sa-n-6` | 40°/s | 20°/s |
| `wp_sa-n-9` | 360°/s | 30°/s |

Harpoon matters most in the base game, because the coordinator plans strikes with it. Without this
correction it turns onto its target too slowly, flies further off axis, and the estimate runs late.
`rgm-84c` and `rgm-84d` leave the key at its default, so only the A variant is affected.

Workshop ammunition uses the key far more: 38 of 106 modded missiles set it, against 3 of 160 in the
base game. Anti-ship examples are `plan_yj-18a` (50 against 15), `knm_nsm_1a`, `knm_3sm_tyrfing`,
`plan_cj-10` and the `usn_rgm-109e` family.

## 3.3 The stage model

The model picks one of three phases each step, by horizontal distance to the predicted intercept:

| phase | selected when | altitude | speed target |
|---|---|---|---|
| 0: loft | lofting, launched beyond `loftEntryDist`, and beyond `finalDist` | `loftAlt` from the game's `LoftCap` | `_maxLoftVelocityInKnots` |
| 1: cruise | within `finalDist` | `cruiseAlt`, or `finalFlightAlt` within `finalFlightDist` | `_maxVelocityInKnots`, held at loft speed outside `loftSpeedHoldDist` |
| 2: terminal | within `diveStart` | `termAlt` | `_terminalVelocityInKnots` |

The boundaries come from the `.ini`. `_loftToSkim` picks which distance ends phase 1:

```
toSkim         = _loftToSkim && _seaSkimmingStartDistToTargetUnity > 0
finalDist      = toSkim ? _seaSkimmingStartDistToTargetUnity : _finalFlightPhaseDistToTargetUnity
cruiseAlt      = _seaSkimmingAltUnity
finalFlightAlt = _finalFlightPhaseAltUnity
finalFlightDist= _finalFlightPhaseDistToTargetUnity
loftEntryDist  = _seaSkimmingStartDistToTargetUnity
```

### Launch range decides whether a round lofts

A round lofts only if it was **launched** outside `_seaSkimmingStartDistToTargetUnity`.

Here is why. Coming out of `ToBearing`, the stage is not `MaintainLoftAlt`. So the clause
`_loftToSkim || stage != MaintainLoftAlt` (`Missile.cs:641`) is true for every ammunition, and the
sea-skimming branch wins. That sets the stage rank to 2. The loft branch needs rank 1 or less, so it
can never run for the rest of the flight.

`_loftToSkim` therefore does not decide whether a round lofts. It decides what a lofted round does
at the boundary. `False` keeps it lofted until the final-flight distance. `True` drops it to
sea-skimming at the boundary.

The model's `lofting` flag is `loftAlt > launchAlt`. That is a property of the ammunition, true at
every range. It means a round *can* loft, not that it *will*. The phase selector applies the
launch-range test separately.

The test only matters when `finalDist` is smaller than the sea-skimming boundary, which is the
`LoftToSkim=False` case. Examples: `wp_ss-n-12` between 50 and 100 nmi, and `wp_ss-n-19` between 80
and 100 nmi. Without the test, the model climbs those rounds to 44,300 and 50,000 ft while the real
rounds sea-skim. The errors are +11.6 s and -4.8 s. The signs differ because a long false loft makes
up its climb time at loft speed, and a short one does not.

### Phase 1 has two altitudes

The game flies `MaintainSeaSkimming` at `SeaSkimmingAlt` and `MaintainFinalFlightAlt` at
`FinalFlightPhaseAlt`. It switches at `FinalFlightPhaseDistToTarget`. Phase 1 covers both: it holds
`cruiseAlt` outside that distance and `finalFlightAlt` inside it.

`FinalFlightPhaseAlt` defaults to `SeaSkimmingAlt` (`AmmunitionParameters`, ini key
`FinalFlightPhaseAlt`), so for most ammunition the two are equal. The split matters most on a shot
that starts inside the final-flight distance and never sea-skims. An `ss-n-3b` fired at 91 km flies
its whole flight at 1,312 ft. A single-altitude model holds 13,200 ft and is off by -4.4 s on a 199 s
flight.

### Loft speed can outlast the loft altitude

The game gives a round `_maxLoftVelocityInKnots` only while its stage is `MaintainLoftAlt`
(`Missile.cs:3143`). **Both** distance-based exits from that stage sit behind a local flag. For
`RequiresTargetToProceed` ammunition, that flag stays false until the seeker activates
(`Missile.cs:413`, activation at `BearingLaunchPrediction.cs:97-108`). Such a round drops to
sea-skimming altitude on cue but keeps loft speed until `max(_seekerActiveRange, _seekerPassiveRange)`.

`loftSpeedHoldDist` holds that distance. Outside it, phase 1 keeps the loft speed while the altitude
schedule runs as normal. Three shipped ammunition declare the flag, and only the two SS-N-3 variants
also loft. For everything else the hold is zero. Without the hold, the model runs the SS-N-3B 72 s
fast and the SS-N-3 51 s fast, by the same amount at every range past the sea-skimming boundary.

### Launch and ToBearing use maximum speed

During Launch and ToBearing the commanded speed is `_maxVelocityInKnots` (`Missile.cs:3142-3145`).
The loft speed only applies in `MaintainLoftAlt`. The model overrides the stage target for that
window. This changes nothing when loft speed equals maximum speed.

### Which descent angle applies

`_finalFlightPhaseMaxAngle` limits one waypoint: the final-flight leg. `Missile.CreateWaypointConfigs`
only builds that leg when `_finalFlightPhaseDistToTarget` is positive. Otherwise the descent to
cruise altitude happens on the sea-skimming leg, which uses `_seaSkimmingMaxDescentAngle`:

```
descentDeg = finalFlightDist > 0 and _finalFlightPhaseMaxAngle > 0
             ? _finalFlightPhaseMaxAngle
             : _seaSkimmingMaxDescentAngle           # 30 deg if that is unset too
```

63 of 853 shipped and workshop ammunition declare different values for the two angles and have no
final-flight leg. For those the choice matters. `usn_agm-84d` declares 30 and 45, and the game's
recorded track holds a flat -45.00° from 20,000 ft to the sea. Always using the 30 would put that
family 2.7 s early on every long shot.

`descentOnsetDeg` (used for the terminal geometry below) stays the larger of the two angles either
way.

### Terminal onset

The dive starts at whichever comes first: the declared terminal distance, or the distance at which
the descent angle can still reach the terminal altitude:

```
descentGeomDist = (alt − termAlt) / tan(max(descentOnsetDeg, 5°))
diveStart       = max(termDist, descentGeomDist)
```

The geometric term matters for a high lofter. Without it, the round arrives too high to dive.

**Kinematic rounds with a Linear terminal leg** have no geometric onset. Every altitude leg of a
kinematic round may exceed its angle limits. So the game holds the previous leg until the terminal
distance, then flies the terminal leg as a straight line from the entry point down to the terminal
height.

The model starts that phase at `termDist`. Each step it steers at the point 1.5 s ahead on the line
(`Waypoint.CalculatePointAtTime` on a Linear leg), not at a pitch fixed at phase entry. The dive
actually starts about 1.5 s earlier. Once the look-ahead reaches past the boundary, the game extends
it into the terminal leg, at the height the round's vertical speed projects there
(`Waypoint.CalculateFuturePointRecursive`). The model steers at the same point, and recorded rounds
show the same early start.

**`_searchForTargetsTime` delays the onset.** The game does not enter `TerminalApproach` on distance
alone. With `SearchForTargetsTime > 0`, the seeker must also hold an echo for that long. The clock
resets on every tick without an echo (`Missile.cs:584-593`). So the missile keeps closing at cruise
speed past its nominal terminal distance. The model subtracts the distance covered during the search:

```
termDist = max( _terminalApproachDist − _maxVelocityInKnots · KU · _searchForTargetsTime , 0 )
```

This changes nothing for ammunition that leaves the field unset.

**Distances are measured to the missile's intercept point, not to the ship** (beta branch). The game
tests these boundaries, the seeker switch-on and every waypoint leg against the flat distance to
`_targetInterceptPosition` (`Missile.cs:374-376`; GAME-BEHAVIOUR.md section 6). The step loop computes
the same point every step (`FlightTime.Lead.cs`):

```
known      = launcher-guided or seeker locked
               ? predTgt
               : targetPos + targetVel · min(t, initialPhaseDur) + vRep · max(t − initialPhaseDur, 0)
tLead      = CalculateLeadInterceptPoint(pos, speed, travelledFlat, known, vRep)
intercept  = known + vRep · tLead                    # kept from the last step when there is no root
switchFlat = horizontal |intercept − pos|
```

- `vRep` is the target's reported velocity, before map-speed rounding (GAME-BEHAVIOUR.md section 4).
- `travelledFlat` is the flat distance flown so far.
- A dead-reckoning round's seeker locks once phase 2 has started and slant range is inside seeker
  range.

`diveStart`, `finalDist`, the final-flight altitude switch, the loft-speed hold and every leg boundary
compare against `switchFlat`. Arrival, steering and drag still use `flatDist` to the predicted ship.

Once `switchFlat` crosses `termDist`, the round stays in phase 2. TerminalApproach is a state in the
game, and a seeker lock can move the known target back outside the threshold. An air target, a
`ForceDirectPoint` weapon, or an unbound drag method keeps `switchFlat = flatDist`.

## 3.4 The pitch command

Within a phase, pitch comes from the altitude error `altErr = stageAlt − alt`. The exception is a
non-kinematic round against a surface target: it follows its waypoint route instead.

### A cruise missile steers at its waypoint

A non-kinematic round does not fly a climb angle to an altitude. `Missile.CreateWaypointConfigs`
(`Missile.cs:2145`) gives it a route. Each waypoint ends at a flat distance to the target, and the
missile steers at a look-ahead point on the active one. `FlightTime.BuildNonKinLegs` rebuilds that
route at setup, in flight order:

| leg | ends at | height | climb / descent limit |
|---|---|---|---|
| loft | `_seaSkimmingStartDistToTarget` | `_maxLoftAlt` | `_maxLoftAngle` / `_finalFlightPhaseMaxAngle` |
| sea-skimming | `_finalFlightPhaseDistToTarget` | `_seaSkimmingAlt` | `_seaSkimmingMaxDescentAngle` |
| final flight | `_terminalApproachDist` | `_finalFlightPhaseAlt` | `_finalFlightPhaseMaxAngle` |
| terminal approach | `_terminalDiveDistance` | `_terminalAlt` | none |
| terminal dive | the target | target height, Linear | none |

Route rules:

- Legs the round is already inside at launch are dropped (`FastForwardWaypoints`).
- A loft leg with `LoftToSkim = False` passes its own settings to the sea-skimming leg when it ends
  (`Waypoint.cs:687`). Such a round lofts on to the final-flight boundary.
- A group leader flies `_groupLeaderAlt` on the final-flight and terminal legs. A round of ammunition
  with `GroupSize > 1` leads its own group when fired alone.
- A leader hands off its group on entering TerminalApproach and rebuilds its route. After that it
  flies only the terminal dive.

The look-ahead point (`Waypoint.CalculatePointAtTime`, `Waypoint.cs:423`) is a lerp from the missile
toward the **target**. The lerp fraction is measured against the distance to the **waypoint**:

```
remaining = flatDist − leg.EndDist
fraction  = min(flatV · T / remaining, 1)          T = 1.5 s (steer) or 8 s (guard)
lead      = flatDist · fraction                    # grows without limit near a boundary
height    = leg.Height, clamped to alt ± lead · tan(limit) while progress < 0.95
targetPitch = atan2(height − alt, lead)
```

`lead` is stretched by `flatDist / remaining`, so the commanded pitch flattens before every boundary.
A lofting round levels off below its loft height before the first boundary, then climbs again after
it.

When the look-ahead runs past a boundary, it continues into the next leg from the boundary, with that
leg's settings. A terminal pop-up leg follows its KappaLoft curve up to `TerminalPopUpHeight`,
limited to `TerminalPopUpAngle`. So a look-ahead that reaches it climbs on that curve instead of
jumping to the leg's end height. While the round flies the pop-up leg, its steering point stays
within `TerminalPopUpAngle` below 0.95 progress, because that waypoint may not exceed its angle
limits.

The pre-apex guard (`Missile.cs:2559-2581`) checks whether the round can turn in time. It compares
the pitch change needed between the 1.5 s and 8 s points with the raw `_maxTurnRate` times pitch's
share of the steering error. If the round cannot make it, the guard commands level flight.

Air-launched rounds fly this route too. That relies on the closest-approach test in
[§5.3](05-loop.md) requiring the slant range to grow. Without that, a round released inside
`_terminalApproachDist` would end its solve part way down the terminal dive.

Captures without the raw route fields, and terminal-loft ammunition, use the law below instead.

### Bang-bang while climbing or diving, proportional while holding

Each law is wrong where the other belongs:

- **Moving to** an altitude, the real missile holds *full* climb until it arrives. Only then does it
  nose over at its turn rate. Bang-bang copies this. The overshoot it produces comes from the
  turn-rate limit and is correct.
- **Holding** an altitude, bang-bang oscillates: pitch saturates one way, overshoots, saturates back.
  On a long cruise this costs real distance. A round can sit at +33° with its altitude barely
  changing, putting `1 − cos 33°` (17.5%) of its speed into a climb that goes nowhere.

So the model latches on first arrival and switches laws:

```
if sign(prevAltErr) != sign(altErr):   altLatched = true      # crossed the stage altitude
prevAltErr = altErr

if altLatched:                                                 # holding → proportional
    look        = max(vel · KU · dt · 20, 50)
    targetPitch = clamp( atan2(altErr, look), −diveDeg, climbDeg )
elif altErr >  0.5:  targetPitch =  climbDeg                   # transiting → bang-bang
elif altErr < −0.5:  targetPitch = −diveDeg
else:                targetPitch =  0
```

Arrival is a **sign change** in the altitude error, not entry into a band. A step can jump over a
band but cannot jump over a sign change. At cruise the loop moves 3 to 5.5 u of altitude per 0.1 s
step, against a band 1 u wide. The latch resets on every phase change.

### The climb angle

The commanded climb is the ammunition's `_maxLoftAngle`. The **exception** is a kinematic lofter
whose loft altitude is above the air-density line. It flies vertical:

```
isHighBallisticLofter = kinematic && lofting && loftAlt > 613.5 u
boostClimbDeg         = isHighBallisticLofter ? 90 : (_maxLoftAngle || 30)
```

`AllowExceedingAngleLimits = (Kinematics != None)` (`Missile.cs:2197`) *allows* a kinematic round to
exceed its commanded angle. Flying above the atmosphere is what *makes* it do so. A kinematic lofter
that stays inside the atmosphere flies its own `_maxLoftAngle`.

The same gate steepens the dive. A high ballistic lofter descends at `descentOnsetDeg`, not
`descentDeg`.

### The launch hold

While `t < _initialFlightPhaseDuration` and the launch attitude is known, the command is the launch
elevation. The round flies off the rail before it flies its stage.

## 3.5 Terminal-loft altitude

Ammunition with `_terminalLoft` does not fly the three-phase profile. It follows a concave arc that
the game generates itself. `BuildAltitudeNodes` returns (flat distance, altitude) nodes for the
shot's launch altitude, target altitude and range. The model computes the same nodes with its own
copy of that function (`FlightTime.AltitudeNodes`, see [§2](02-parameters.md)).

The model follows the arc by aiming at a point one look-ahead further along it:

```
xNow     = flatDistTotal − flatDist
look     = max(vel · KU · dt · 20, 50)
altAhead = interpolate(altNodes, min(xNow + look, flatDistTotal))
pitch    = −clamp( atan2(alt − altAhead, look), −climbDeg, descentDeg )
```

If the nodes are missing, it falls back to a glide: once at loft altitude, descend at the angle that
reaches the target, capped at `descentDeg`.

Every kinematic lofter follows this curve, not only terminal-loft ammunition. The game flies any
`Kinematics != None` round by `Waypoint.KappaLoft`, whether `TerminalLoft` is set or not.
`BuildAltitudeNodes` is the game's sampled form of that curve.

Once the nodes exist, each step's command comes from a port of the live curve
(`Waypoint.GetOrComputeLoftParams` and `BallisticHeightAt`), not from the samples:

- the curve starts where the round is when its initial phase ends;
- it ends on the line to the target, at the leg's end distance;
- it is read at the steering point's progress, by distance to the target;
- there is no `_maxLoftAngle` clamp.
