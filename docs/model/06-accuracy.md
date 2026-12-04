# 6. Accuracy, assumptions and limits

[← The loop](05-loop.md) · [index](00-index.md) · next: [Diagnostics](07-diagnostics.md)

## 6.1 Accuracy

Real flights on the beta branch, solo shots at isolated targets. *Gap* = actual flight − estimate at
launch (the log's `gap` line). **Positive = the round arrived late.**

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

**Non-kinematic: mean |gap| 0.55 s, maximum 2.7 s** over 36 shots of 40 s to 16 min. The game's own
`EstimateShot` is 3 to 69 s off on the same shots.

- The largest errors are `ss-n-3b` at long range (up to 2.7 s), the only lofter fired far off the bow.
- **Off-bearing launches** used to read 1 to 2 s late (`ss-n-19` at 76°, `ss-n-12` at 103°,
  `rgm-109b` abeam). The coupled turn and waypoint route removed most of it: a later `rgm-109b` pair
  at 1.7° and 88.9° read +0.54 and +0.09 s.
- **Kinematic shots** vary by several seconds between identical shots (`yj-20` +3.3 then −1.3 s), so
  read one shot as one sample from that spread (§6.2).
- **The waypoint route** cut the worst lofter errors offline from −1.72 to −0.51 s (`ss-n-19`), −1.00
  to −0.38 s (`ss-n-12`), −0.86 to −0.18 s (`ss-n-3b`). Four later live shots at 110 nmi: −0.1 to
  −0.6 s.
- **Test against isolated targets.** In a formation, rounds hit whatever their seeker finds first, so
  their flight times say nothing about the model. In a 152-order strike on eleven ships, 15 of 16
  rounds switched targets; the one that did not came in +0.7 s on 438 s. Such rounds log
  `SKIPPED, seeker switched`.

## 6.2 Random motor performance

The game multiplies each round's thrust by a random 0.98 to 1.02 (`Missile.cs:62`).

| class | effect | spread |
|---|---|---|
| kinematic | thrust is integrated, so the roll adds up over the flight | 1.4 to 4.3% of flight time |
| non-kinematic | only changes how fast the round reaches its commanded speed | 0.03 to 0.06% |

No estimate can beat the kinematic spread.

## 6.3 Assumptions and limits

- **Surface targets.** An air target is aimed at the surface below it.
- **Constant target velocity**, plus the game's evasive boost. Hard turns after launch are not
  predicted.
- **Target map speed** follows float32 rounding (GAME-BEHAVIOUR.md §4). A ship that crosses a power of
  two, or a step change after launch, is not predicted.
- **Three phases** for the altitude law (loft, final, terminal) with instant speed changes.
- **Beta only.** On public the game's simulator does the timing.
- **0.1 s step.** Arrival is found at the start of the first step inside the hull (about 0.04 s late on
  average), and position rounds on a different float grid than the game's tick. Both are small and
  left in.

## 6.4 Error from the game itself

- **Motor roll** (§6.2).
- **Sustainer burnout bug.** `CalculateThrustOverTime` returns `remainingTime * timeWindow` on the
  burnout step, dropping the acceleration. The model calls the same function, so it copies the bug, as
  it should. At most `sustainerAccel · 0.1` kn on one step.
- **Wobble** (`WobblingStrength`) is not modelled; cosmetic.
- **Snake search** is not modelled. No shipped missile is affected (torpedoes use another mover, and
  the two missiles with a search mode search at max speed). The modded `plan_yj-18` searches at
  1,824 kn and would arrive early if it reaches terminal without an echo.
- **`TerminalDelay`** only gates the terminal turn split; none of the 446 shipped ammunition sets it.
- **Moving launcher:** the mover adds platform speed for every unit; the game's `MaxRangePrecise` only
  for aircraft. The model follows the mover.
- **Vacuum brake** follows the seeker window, since live lock state is unknown at planning time
  ([§4.4](04-speed.md#44-the-vacuum-brake)).
