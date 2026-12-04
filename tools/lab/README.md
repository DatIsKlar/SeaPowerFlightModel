# Offline replay lab

Replays solver inputs captured in game, without the game. Two live flights never start from the same
geometry and each rolls its own ±2% motor performance; a replay of one captured input removes both, so
any difference between two runs comes from the model alone.

## Setup

Create `FlightModel.local.props` at the repository root with `<GameDir>` pointing at Sea Power, then
`dotnet build tools/lab/Lab.csproj -c Release`. The lab copies the installed game's
`Seapower-Scripts.dll`, so it replays the branch you have installed. Check with
`strings -n 6 bin/Release/net8.0/Seapower-Scripts.dll | grep -c '^EstimateShot$'` (1 = beta).

Captures come from the mod with `TraceFlightModel` on: one `.solveinput` and one `.result` per round in
`BepInEx/AutoTOT-solve/`.

## Commands

`dotnet run -- <command> ...`. `-` as a directory means the stored corpus, so `score -` is the usual
command. Sweeps default to steps 0.1 (production), 0.05, 1/30, 1/60 and 0.005 s.

| command | what it does |
|---|---|
| `<dir-or-file> [step ...]` | replay at several step sizes |
| `score <corpus> [step ...]` | score every round against what it flew |
| `parity [corpus] [--launch-estimate]` | the lab must reproduce `InGameEstimate` to 0.0005 s |
| `selftest [corpus]` | fixed checks of selectors, route builder, legacy captures |
| `import <captures> [corpus]` / `index [corpus]` | add captures (never overwrites) / rebuild `index.csv` |
| `trace <input> [step] [--motor m]` | one round with the full step trace |
| `pathcmp <input> [--no-hull] [--time]` | model vs recorded flight at the same distance (or time); `dt` shows where time is lost |
| `stepcmp <input> [stepA] [stepB] [every] [--raw t0 t1]` | the model at two step sizes side by side |
| `climb <input>` | recorded vs model altitude and speed |
| `motor <input> [scale ...]` | how the answer moves with the motor roll (game: about 1.15× the flight) |
| `leadcheck`, `popcheck`, `kappacheck` | check a ported game function against recorded guard frames |
| `readouts [corpus] [--rounds]` | the game's own map readouts against the flight |
| `schedule <runs> [...]` | score launch timing from `tools/livetest/runs` |

`AUTOTOT_SCORE_CSV=<file>` writes one keyed row per round from `score`; `AUTOTOT_SCHEDULE_CSV` does the
same for `schedule`.

## Scoring rules

- **Sign:** `offGap` = actual flight − offline estimate. Positive = the model predicted too little.
  `index.csv`'s `actualMinusLaunchEstimate` uses the estimate recorded in game instead; do not mix them.
- Each round replays with its **own** motor roll, physics-step timeline, and the rail it actually
  flew (a ship with two opposed launchers can fire from the other one).
- A **grouped salvo** is scored on its last round only; earlier rounds wait for the formation.
- **Excluded:** no arrival, retargeted, several rounds sharing one input, and old captures whose step
  changed mid-flight without a recorded timeline. Consider excluding targets that turned hard after
  launch by hand.
- A capture is only comparable with the build that made it; check `parity` first.

## A/B switches

On by default (set to `1` to turn off): `AUTOTOT_NO_WAYPOINT_LEGS`, `NO_LEAD_SWITCH`,
`NO_HULL_ARRIVAL`, `NO_POPUP_LOOKAHEAD`, `NO_POPUP_CLAMP`, `NO_TERMINAL_TURN_STAGE`, `NO_LIVE_KAPPA`,
`NO_ROTATE_DEADBAND`, `NO_KIN_TERMINAL_LINE`, `NO_KIN_LINE_LOOKAHEAD`, `NO_SEEKER_BRAKE`,
`NO_DOUBLE_CLOCK`, `NO_TOBEARING_OWN_PITCH`, `NO_FLOWN_HEADING` (all prefixed `AUTOTOT_`). Each turns
off the matching correction described in `docs/model/`.

Counterfactuals, off by default: `AUTOTOT_ARRIVAL_INTERP`, `GAME_ROUNDING`, `MOTOR_SUBSTEPS`,
`BURNOUT_SUBSTEPS`, `LAUNCH_PHASE_RECORDED`, `THRUST_FRAMES=n`, `THRUST_LAG=s|auto|recorded`. They test
ideas that are not in the mod.

## Corpus

`corpus/` holds one `.solveinput`/`.result` pair per round, checked in. `index.csv` is generated. Each
`.result` carries the flight track, stage and group events, motor roll, physics-step changes and the
game's guard terms. `AmmoFingerprint` tells two versions of a modded missile apart.

## How it works

The lab compiles the mod's own simulation sources and calls the game's real thrust and drag. The only
substitutes are `Quaternion.Euler` and `Quaternion.RotateTowards`, which are native Unity calls; the
`AUTOTOT_OFFLINE` build swaps in managed versions. `parity` confirms the replay matches the game.
