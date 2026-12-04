# 5. The integration loop

[← Speed](04-speed.md) · [index](00-index.md) · next: [Accuracy](06-accuracy.md)

`IntegratedEndTimeCore(unit, ap, target)` in full, using the source's variable names. It is forward
Euler with a fixed `dt = 0.1 s`. It returns the intercept time in seconds, or −1 to decline.

## 5.1 Setup, once per shot

Setup reads live game state on the main thread. The loop (5.2) is a pure function of the snapshot and
can run on a worker ("Threading" in AutoTOT's
[`ARCHITECTURE.md`](https://github.com/DatIsKlar/Sea-Power-Auto-Time-on-Target/blob/main/docs/ARCHITECTURE.md)).
Anything that reads the shooter, the target, or a field the game rewrites in flight belongs in setup.

```
EnsureSimLookup()                                   # resolve reflection handles (§2.3)
if !_simIsBeta or thrust handle missing: return −1   # → next tier

nonKin      = ap.Kinematics == None                  # speed branch selector
targetPos   = target.transform.position
launcher    = ResolveLauncher(unit, ap, targetPos)   # the firing-arc pick the engage task takes
launchPos   = mean of launcher's cells               # Unity units; unit.transform.position when it
                                                     # has none (GAME-BEHAVIOUR.md section 5)
targetVel   = TargetMapVelocity(target)              # rate a surface ship realises (§6.3), + evasive boost
dragFactor  = ap.GetDragFactor(isAir)
targetAlt0  = max(targetPos.y, 0)                    # surface-target floor
maxFlight   = ap._maxFlightTime > 0 ? ap._maxFlightTime : 600

# --- class gates (§4.5) ---
loftAlt     = LoftCap(ap, launchAlt, targetAlt0)     # the game's own flown loft altitude
lofting     = loftAlt > max(launchAlt, 0) + 0.5
isTerminalLoft        = ap._terminalLoft
isHighBallisticLofter = !nonKin && lofting && loftAlt > 613.5

# --- rates (§3.2) ---
boostClimbDeg = isHighBallisticLofter ? 90 : (ap._maxLoftAngle || 30)
turnRate      = ap._maxTurnRateDegrees || 5
if nonKin && ap._supportsBanking:  turnRate += 60    # the roll budget lands on pitch,
                                                     # except under a ToBearing override (§3)

# --- launch geometry (§3.1) ---
pick        = launcher whose horizontal rail bearing is closest to the target
rail        = pick._containers[0]._gunObject ?? pick._vwp._containerBaseObject
fixedRail   = !_isMountRotatable && !_areContainersRotatable
launchPitch = fixedRail ? clamp(asin(rail.forward.y), 0, 90)
                        : recomputed aim (target elevation − mount pitch, clamped to the arc)
initialPhaseDur = max(ap._initialFlightPhaseDuration, 0)
launchHeading   = (fixedRail && rail not vertical) ? horizontal(rail.forward) : none

# --- stage boundaries and speeds (§3.3) ---
maxVelKn/loftVelKn/termVelKn, decelPerStep = _deceleration · 9.81 · dt
toSkim    = ap._loftToSkim && _seaSkimmingStartDistToTargetUnity > 0
finalDist, finalAlt                                  # sea-skim pair or final-phase pair
termDist  = ap._terminalApproachDist
          − maxVelKn · KU · ap._searchForTargetsTime  # floored at 0
termAlt, descentDeg, descentOnsetDeg
altNodes  = AltitudeNodes(...) if kinematic lofter else null   # copy of the game's BuildAltitudeNodes

pos = launchPos;  velKnots = unit._velocityInKnots;  t = 0
prevPitch = launchPitch >= 0 ? launchPitch : 0
altLatched = false;  altLatchPhase = −1;  prevAltErr = NaN
```

## 5.2 Per step

```
while t < maxFlight:

    predTgt  = targetPos + targetVel · t                  # moving-target lead
    flatDist = horizontal distance |predTgt − pos|

    # --- intercept: the hull, closest approach, or inside the radius ---
    slantDist = |predTgt − pos|                           # 3-D, not flattened
    rel       = pos − predTgt
    arrived   = hull ? hull.segmentHits(prevRel, rel) : flatDist < 3
    if (flatDist > prevFlat and slantDist > prevSlant and t > dt and hasClosed) or arrived:
        return velKnots < ap.MinVelocity · 1.1 ? −1 : t   # reject a too-slow arrival
    prevFlat = flatDist;  prevSlant = slantDist;  prevRel = rel

    # --- heading (§3.1) ---
    horizDir = unit vector toward predTgt, flattened
    if launchHeading is set:
        if t >= initialPhaseDur:
            launchHeading = RotateTowards(launchHeading, horizDir, turnRate · dt)
        horizDir = launchHeading

    # --- switch distance (§3.3, beta branch) ---
    switchFlat = flatDist                                 # air target, ForceDirectPoint
    if the round leads its intercept point:
        intercept  = known + vRep · leadTime(pos, velKnots, travelledFlat, known, vRep)
        switchFlat = horizontal distance |intercept − pos|
        terminalLatched |= switchFlat <= termDist

    # --- stage selection (§3.3) ---
    descentGeomDist = (pos.y − termAlt) / tan(max(descentOnsetDeg, 5))
    diveStart       = max(termDist, descentGeomDist)
    if   switchFlat <= diveStart or terminalLatched:
                                  phase = 2;  stageAlt = termAlt;   stageTgt = termVelKn
    elif switchFlat <= finalDist: phase = 1;  stageAlt = finalAlt;  stageTgt = maxVelKn
    elif lofting:                 phase = 0;  stageAlt = loftAlt;   stageTgt = loftVelKn
    else:                         phase = 1;  stageAlt = finalAlt;  stageTgt = maxVelKn

    if t < initialPhaseDur or inToBearing:  stageTgt = maxVelKn     # Launch/ToBearing command

    # --- pitch command (§3.4) ---
    altErr  = stageAlt − pos.y
    diveDeg = isHighBallisticLofter ? descentOnsetDeg : descentDeg

    if phase != altLatchPhase:  altLatchPhase = phase; altLatched = false; prevAltErr = NaN
    if sign(prevAltErr) != sign(altErr):  altLatched = true          # crossed the stage altitude
    prevAltErr = altErr

    if altLatched:                                                   # holding → proportional
        look        = max(velKnots · KU · dt · 20, 50)
        targetPitch = clamp(atan2(altErr, look), −diveDeg, boostClimbDeg)
    elif altErr >  0.5:  targetPitch =  boostClimbDeg                # transiting → bang-bang
    elif altErr < −0.5:  targetPitch = −diveDeg
    else:                targetPitch =  0

    if isTerminalLoft and lofting:  targetPitch = follow altNodes over the lookahead   # §3.5
    if launchPitch >= 0 and t < initialPhaseDur:  targetPitch = launchPitch            # §3.1

    pitchDeg  = MoveTowards(prevPitch, targetPitch, turnRate · dt)   # finite slew → loft overshoot
    pitchRate = (pitchDeg − prevPitch) / dt

    # --- speed (§4) ---
    thrust = CalculateThrustOverTime(ap, isAir, t, dt);  motorBurning = thrust > 0
    if nonKin:
        seek stageTgt at _acceleration / decelPerStep                # no drag
    else:
        velKnots += thrust
        inVacuumDive = phase == 2 and pos.y > 613.5 and pitchDeg < −40
        targetAltArg = inVacuumDive ? pos.y : predTgt.y              # the vacuum brake
        velKnots −= CalculateDrag(pos.y, velKnots·KU, dt, −pitchDeg, dragFactor,
                                  motorBurning, targetAltArg,
                                  ap.LiftFactor, ap.MinVelocity, −pitchRate)
        # no stage-speed clamp: kinematic is thrust − drag, uncapped

    if velKnots < 1:  return −1                                      # stalled → next tier

    # --- position ---
    dir  = horizDir · cos(pitchDeg) + up · sin(pitchDeg)             # +pitch = climbing
    pos += velKnots · KU · dt · dir

    accumulate phase timings and peak altitude;  emit sim-track on the sampling schedule
    prevPitch = pitchDeg;  t += dt;  clock += dt           # clock is double: see below

return −1                                                            # out of range
```

## 5.3 Arrival and the returned time

The loop stops at the first step where:

- the step passes through the target's **hull** (surface ships, swept slab test, since a hypersonic
  round moves more than a hull's height per step); or
- it comes within **3 u** horizontally (other targets); or
- horizontal **and** slant distance both start growing (closest approach passed).

Slant distance is needed for diving rounds: a round dropping straight down holds x and z still while
the target moves away. A horizontal-only test ended a 56.8 s `usn_agm-84d` flight at 7.1 s.

The hull is sized by what the shooter's side knows:

| contact | hull |
|---|---|
| identified | the target's own collider |
| size class shown (any sensor but passive sonar or ESM) | that class's representative hull ([§2](02-parameters.md)) |
| otherwise | the `Medium` hull |

The returned time is `clock`, a double sum of the steps. The float32 `t` drifts (0.05 s short by
400 s at 1/60 s steps); comparisons inside the loop still use `t`.
