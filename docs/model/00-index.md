# The AutoTOT flight-time model

AutoTOT makes missile salvos arrive together. To do that it must know, before launch, how long each
round will fly for a given weapon, range and launcher. This folder explains how that number is made.

The core is a **forward-Euler step integrator**. It flies the missile in simulation at a fixed 0.1 s
step. It calls the game's own thrust and drag functions through reflection and copies the guidance
state machine the live mover runs. There are no per-missile constants and no curve fitting. Every
input is a game constant, an ammunition `.ini` field, or a value a game method returns.

## Read in order

| # | file | what it answers |
|---|---|---|
| 1 | [Overview](01-overview.md) | why an integrator, the no-fitting rule, the fallback chain, when the model declines |
| 2 | [Parameters & reflection](02-parameters.md) | every `.ini` field read, every game method called, every constant and its derivation |
| 3 | [Trajectory](03-trajectory.md) | launch geometry, the stage model, pitch command and slew, altitude hold, dive onset |
| 4 | [Speed](04-speed.md) | thrust and drag, the two speed branches, the vacuum brake, the class taxonomy |
| 5 | [The loop](05-loop.md) | setup and the annotated per-step pseudocode |
| 6 | [Accuracy](06-accuracy.md) | the accuracy band, why it differs by ammunition class, assumptions and limits |
| 7 | [Diagnostics](07-diagnostics.md) | every log line the model emits and how to read it |

See also AutoTOT's [`ARCHITECTURE.md`](https://github.com/DatIsKlar/Sea-Power-Auto-Time-on-Target/blob/main/docs/ARCHITECTURE.md) for the mod as a whole.
