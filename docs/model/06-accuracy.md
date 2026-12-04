# 6. Accuracy, assumptions and limits

[← The loop](05-loop.md) · [index](00-index.md) · next: [Diagnostics](07-diagnostics.md)

## 6.1 Accuracy

Measured against real flights on the beta branch, with the integrator handling every shot.

*Gap* = actual flight time − the estimate made at launch, from the rail the round actually left. It
is the same number the log's `gap` line reports (`LaunchDiagnostics.RetireDeadTrackers`).
**Positive means the estimate was too SHORT** and the round arrived late. Negative means it arrived
early.

| shot | class | launch | geometry | gap | flight |
|---|---|---|---|---|---|
| yj-18a | non-kinematic sea-skimmer | 90° | on-bearing / abeam | -0.3 / -0.3 / -0.1 s | 401 / 395 / 396 s |
| ss-n-12 | non-kinematic lofter | 17.5° | on-bearing | -0.2 s | 615 s |
| rgm-84d | non-kinematic sea-skimmer | 35° | rail on-bearing / abeam | +0.7 / +0.2 / +0.5 s | 509 / 502 / 502 s |
| rim-66b | trainable-rail SAM | 15° | aims before firing | -0.1 s | 40 s |
| ss-n-19 | non-kinematic lofter | 45° | on-bearing | -0.8 s | 725 s |
| ss-n-19 | non-kinematic lofter | 45° | on-bearing / 72° off | -0.7 / +0.2 / +0.2 s | 387 s |
| rgm-109b | non-kinematic cruise | 90° | on-bearing | -1.1 s | 500 s |
| rgm-109b | non-kinematic cruise | 90° | **abeam** | +0.9 / +1.0 s | 500 s |
| ss-n-3b | non-kinematic lofter, seeker-gated | 25° | 77° off, four ranges | -0.4 / -1.0 / -2.5 / -2.7 s | 197 / 585 / 729 / 580 s |
| ss-n-3 | non-kinematic lofter, seeker-gated | 0.5° | on-bearing, three ranges | -0.2 / -0.3 / -0.8 s | 565 / 418 / 708 s |
| ss-n-22b | non-kinematic lofter | 15° | on-bearing, two ranges | -0.6 / -0.3 s | 224 / 115 s |
| ss-n-22 | non-kinematic sea-skimmer | 15° | on-bearing | +0.1 s | 119 s |
| ss-n-12 | non-kinematic lofter | 17.5° | on-bearing, three ranges | -0.4 / +1.0 / +0.5 s | 423 / 254 / 143 s |
| ss-n-19 | non-kinematic lofter | 45° | on-bearing, three ranges | -0.5 / +0.7 / +0.1 s | 437 / 302 / 170 s |
| hhq-9b | kinematic terminal-loft | 90° | on-bearing | -0.8 s | 102 s |
| yj-20 | kinematic high ballistic lofter | 90° | on-bearing | +1.4 s | 180 s |
| ss-n-19 | non-kinematic lofter | 45° | on-bearing / 76° off | -0.9 / +0.3 s | 483 / 484 s |
| ss-n-12 | non-kinematic lofter | 17.5° | on-bearing / 103° off | -0.3 / +1.8 s | 410 / 411 s |
| ss-n-3b | non-kinematic lofter, seeker-gated | 25° | trainable mount, left on-bearing | -1.0 s | 566 s |
| yj-18a | non-kinematic sea-skimmer | 90° | on-bearing / 91° off | -0.6 / -0.4 s | 512 / 509 s |
| yj-20 | kinematic high ballistic lofter | 90° | on-bearing / 91° off | +3.3 / -1.3 s | 126 / 121 s |
| hhq-9b | kinematic terminal-loft | 90° | on-bearing / 90° off | -2.2 / +2.4 s | 120 / 126 s |

**Non-kinematic: mean |gap| 0.55 s, maximum 2.7 s** over 36 measurements. Flights run from 40 s to
16 minutes. The game's own `EstimateShot` is 3 to 69 s off on the same shots.

Two solo test sets give tighter figures:

- nine shots at isolated targets, six ammunition, 90 to 320 km: **mean |gap| 0.51 s, maximum 1.0 s**;
- eleven shots covering the turn-budget corrections in
  [§3.2](03-trajectory.md#two-corrections-to-the-base-rate): **0.64 s mean over six non-kinematic
  shots**, 2.30 s over five kinematic ones. Every shot hit. Six of the eleven were fired 76° to 103°
  off the launch bearing, so this set carries more orientation error.

The largest residual is `ss-n-3b` at long range, 1.0 to 2.7 s. It is the only round fired 77° off
the bow while also lofting, and the error is about the size of the off-bearing effect below.

### Why launch geometry is listed

Where a row has several figures, the shot was flown in more than one geometry or at more than one
range. Geometry changes the cost of the same missile:

- a launcher that cannot train fires along its own bearing;
- a vertical cell launches facing the ship's heading;
- pitch and heading share one turn budget
  ([§3.1](03-trajectory.md#31-launch-geometry), [§3.2](03-trajectory.md#pitch-and-heading-share-one-turn-budget)).

Geometry is measured, not assumed. A ship turns to unmask a launcher before firing, so the actual
launch bearing can differ from the intended one. Each estimate is scored against the geometry that
happened. In the `ss-n-19` rows, the ship swung toward the target, so the shots left 72° off the bow
instead of abeam.

### Off-bearing launches

An off-bearing launch can be under-charged. Every round flown in both geometries moved the gap
positive when fired off bearing: 1.2 s on `ss-n-19` at 76°, 2.1 s on `ss-n-12` at 103°, 2.0 s on
`rgm-109b` abeam. The effect scales with time spent turning. `yj-18a` turns through a similar angle
about five times faster and shifts only 0.2 s.

The coupled turn and the waypoint route ([§3](03-trajectory.md)) remove most of it. A later
`rgm-109b` pair, fired 1.7° and 88.9° off bearing, averaged +0.54 and +0.09 s. That difference is
smaller than the first pair's own 0.68 s spread. The `ss-n-19` and `ss-n-12` figures above were taken
before those changes. Two rounds per geometry cannot bound a smaller effect.

### Kinematic shots are noisy

Kinematic figures vary between runs by more than most effects being measured ([§6.2](#62-the-accuracy-floor-is-per-ammunition-class)).
They are not comparable between ranges. Repeat pairs show it: `yj-20` gave +3.3 then -1.3 s, and
`hhq-9b` gave -2.2 then +2.4 s. That is a 4.6 s spread on about 123 s of flight, inside their own
1.4 to 4.3% floor. Treat one kinematic shot as one sample from that band, not as a point value.

### The waypoint route

Non-kinematic rounds fly the game's waypoint route, not a climb command per stage altitude
([§3.4](03-trajectory.md#a-cruise-missile-steers-at-its-waypoint)). Replayed offline on the same
inputs, the route cuts the worst solo gap:

| ammo | climb-command model | waypoint route |
|---|---|---|
| `ss-n-19` | -1.72 s | -0.51 s |
| `ss-n-12` | -1.00 s | -0.38 s |
| `ss-n-3b` | -0.86 s | -0.18 s |
| `rgm-109b` on bearing | +0.90 s | 0.00 s |

Recorded altitude and pitch now match the model through the pitch-over, level-offs, step-downs and
terminal glide, not only in total time. Four shots flown with the route at 109 to 111 nmi, where the
lofters had been worst:

| shot | class | launch | geometry | gap | flight |
|---|---|---|---|---|---|
| ss-n-12 | non-kinematic lofter | 17.5° | on-bearing, two shots | -0.1 / -0.3 s | 282 / 285 s |
| ss-n-19 | non-kinematic lofter | 45° | on-bearing, two shots | -0.4 / -0.6 s | 347 / 349 s |

The offline replay matched the in-game estimate to the millisecond on these shots
([§7.8](07-diagnostics.md#78-solver-captures-and-offline-replay)).

### Test against isolated targets

Every shot above was fired at a single ship with nothing nearby. That condition is part of the
measurement.

Against a **formation**, the numbers cannot be reproduced, and the estimator is not the reason.
These missiles have their own active seeker and do not split up like a grouped salvo. A round sent at
a ship deep in a formation locks onto whatever it sees first and hits a ship in front. Its flight is
shorter than the estimate by however much closer that ship was, often tens of seconds.

The mod detects this and does not count it as error. The round's impact line is tagged
`[RETARGETED -> ...]`, and its `gap` line reads `SKIPPED, seeker switched` ([§7](07-diagnostics.md)).
In one 152-order strike on eleven ships in company, 15 of 16 scorable rounds switched targets. The one
round that reached its assigned ship came in at **+0.7 s on a 438 s flight**.

A formation strike shows seeker behaviour, not model accuracy. Validate against isolated targets.

## 6.2 The accuracy floor is per ammunition class

The game rolls a random **±2% motor-performance multiplier** per missile at launch (`Missile.cs:62`,
applied to thrust at `:3133`). Its effect on flight time depends on the speed branch:

| class | how the roll propagates | observed spread |
|---|---|---|
| **kinematic** | thrust is integrated directly into speed, so the multiplier compounds over the whole flight | **1.4–4.3%** of flight time |
| **non-kinematic** | speed converges on a commanded stage target, which the multiplier only affects the *approach rate* to | **0.03–0.06%** |

A kinematic round is noisy by design. The same shot fired twice can differ by seconds, and no
estimate can beat that spread. A non-kinematic round is nearly deterministic.

## 6.3 Assumptions and limitations

- **Surface targets.** Aim and schedule assume a sea-level target
  (`targetAlt0 = max(targetPos.y, 0)`). An air target is aimed at the surface below it.
- **Constant-velocity target.** The lead is `targetPos + targetVel · t`, plus the same evasive boost
  the game's own estimator uses. A target that turns hard mid-flight is not modelled.
- **A surface target moves at the rate it realises, not the rate it reports.** Every tick the game
  adds `_velocityVecInUnity · dt` to the ship's float32 position. That add rounds to a whole number of
  the coordinate's float spacings. So `targetVel` applies the same rounding per component, at the
  solve's position and at the base step the game has held over the last minute
  ([GAME-BEHAVIOUR.md §4](https://github.com/DatIsKlar/Sea-Power-Auto-Time-on-Target/blob/main/docs/GAME-BEHAVIOUR.md#4-a-slow-ships-map-speed-depends-on-where-it-is)).
  Example: a 6.6 kn ship heading along one axis, 2,048 to 4,096 u from the centre tile, moves at 0.87
  of its reported speed. Over a 500 s flight that shifts the aim point by more than 200 m. Not
  predicted: a ship that crosses a power of two during the flight, and a physics-step change or map
  recentre after launch.
- **Off-bearing launches may be under-charged.** This measured 1 to 2 s on four ammunition before the
  coupled turn and waypoint route. A later `rgm-109b` pair no longer shows it above its own scatter
  ([§6.1](#off-bearing-launches)).
- **Three phases, not the game's full stage list.** The altitude law collapses the guidance machine to
  loft, final and terminal, with instant speed changes. Its boundary values fit that collapsed form.
  Feeding it the game's five-stage waypoint boundaries makes it *worse*, because those assume gradual
  transitions.
- **Beta branch only.** On public the model is off and the game's own simulator drives timing
  ([§1](01-overview.md#branch-behaviour)).
- **Fixed 0.1 s step.** No adaptive stepping. A 16-minute flight is about 9,600 steps; the 0.5 s
  result cache keeps that off the per-frame path. The step leaves two known effects:
  - Arrival is found at the start of the first step inside the hull. An estimate can read up to one
    step late, about 0.04 s on average against the game's own step.
  - The model's position rounds on the float32 grid by a different increment than the game's physics
    tick ([GAME-BEHAVIOUR.md §4](https://github.com/DatIsKlar/Sea-Power-Auto-Time-on-Target/blob/main/docs/GAME-BEHAVIOUR.md#4-a-slow-ships-map-speed-depends-on-where-it-is)).
    This only matters far from the centre tile at high speed.

  Both are measured and left in. Correcting the first alone makes four families' remaining positive
  bias worse.

## 6.4 Error the model cannot remove

These come from the game, not the model. They limit how good any estimate can be. They are listed so
nobody spends a test run chasing them.

- **`MotorPerformance` is rolled per round.** Each missile draws a thrust multiplier in [0.98, 1.02]
  at launch and keeps it. That is a ±2% thrust noise floor under every estimate. Section 6.2 gives
  what it costs in seconds per ammunition class.
- **A game bug the model copies on purpose.** When a step straddles sustainer burnout,
  `CalculateThrustOverTime` returns `remainingTime * timeWindow`. That is seconds squared; the
  sustainer acceleration it should multiply is missing. The mod calls the function instead of
  reimplementing it, so it inherits the bug. That is correct, because the bug is what the game flies.
  The losses differ slightly: the mover hits the bug with a 0.0333 s window, the model with 0.1 s. The
  model can lose up to about 3 times the impulse on that one step, at most `sustainerAccel * 0.1`
  knots, and only for ammunition with a sustainer. Fixing it in the model would make the model wrong.
- **Wobble is not modelled.** `WobblingStrength` and `VerticalWobblingStrength` add a sine-wave
  heading and pitch offset outside ToBearing, when above 0.1. The effect is cosmetic in size.
- **Snake search is not modelled.** On terminal entry with a non-zero `SearchMode`, the mover can
  enter `EnterSearchMode` and `PerformSnakeSearch`, which weaves at `SearchVelocity`. No shipped
  missile is affected:
  - 43 of the 45 shipped ammunition with a search mode are torpedoes, which do not use the missile
    mover.
  - The other two (`usn_rgm-109b`, `usn_ugm-109b`) search at their `MaxVelocity`, so speed does not
    change.
  - Both states exit to `TerminalApproach` as soon as the seeker holds an echo. That is the same
    condition that ended cruise.

  It matters for a modded round whose `SearchVelocity` differs from `MaxVelocity`. One is installed:
  the PLAN Pack `plan_yj-18` searches at 1,824 kn against a `MaxVelocity` of 530 (its supersonic
  sprint). A yj-18 that reaches terminal with no echo flies over three times faster than the model
  says, and the estimate runs late by that leg. `yj-18a` and `yj-18c` declare no search mode.
- **`TerminalDelay` only gates the turn split.** The mover refuses `TerminalApproach` until
  `elapsedSinceLaunch` passes `TerminalDelay` (default `0.8 * GoActiveTime`; none of the 446 shipped
  ammunition sets it). The model applies it where it matters: whether a round launched inside
  terminal distance uses its terminal vertical rate ([§3.1](03-trajectory.md#pitch-and-heading-share-one-turn-budget)).
  Phase-2 speed and altitude ignore it, since the delay is seconds and the terminal distance is tens
  of kilometres.
- **For a moving surface launcher, the game's own estimator disagrees with the mover. The mover is
  right.** The mover seeds launch speed from the platform for every unit. `MaxRangePrecise` does so
  only for air units. The model follows the mover on purpose. Do not "fix" it toward that tier.
- **The vacuum brake follows the seeker window, not live lock state.** The model's `dragTargetAlt`
  copies the mover's `CurrentTarget ? target.y : own y`. Live lock state is unknown at planning time,
  so the model opens the brake between seeker switch-on and detection range
  ([§4.4](04-speed.md#44-the-vacuum-brake)). Captures without the seeker range fall back to the
  -40° pitch and phase-2 gate.
