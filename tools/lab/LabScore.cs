using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using SeaPower;
using UnityEngine;

namespace AutoTOT.Lab
{
    /// <summary>
    /// Scoring: the score command against recorded flights, and parity against the in-game solve.
    /// </summary>
    internal static partial class Program
    {
        /// <summary>
        /// Does the lab fly the model the game ran? Each rich-flight-v3 input records what the mod's step loop
        /// returned for it (InGameEstimate) and the step it used. Replaying that input at that step, with motor
        /// 1.0 as the estimator assumes, must give the same number. If not, the lab is replaying a different
        /// model and every offline score is suspect.
        ///
        /// Only captures from the build the lab is compiled from can match. --launch-estimate falls back to
        /// EstAtLaunch for older captures. On those builds that value came through the estimate cache and may
        /// be from an earlier solve at another position, so a small difference proves nothing.
        /// </summary>
        /// <summary>
        /// Turns the recorded step timeline ("t:step" per change) into a schedule the replay can fly. Empty or
        /// malformed gives null, which keeps the round excluded instead of replaying a guessed step.
        ///
        /// The first entry is the step at first sighting, a few tenths of a second after launch. It is taken to
        /// hold from t = 0; nothing better exists for those frames, and 0.2 s of a 100 s flight cannot matter.
        /// </summary>
        private static FlightTime.OfflineStepSchedule ParseStepSchedule(string field)
        {
            if (string.IsNullOrWhiteSpace(field)) return null;
            string[] parts = field.Split(';');
            var at = new List<float>(parts.Length);
            var dt = new List<float>(parts.Length);
            foreach (string entry in parts)
            {
                if (entry.Length == 0) continue;
                int colon = entry.IndexOf(':');
                if (colon <= 0) return null;
                if (!float.TryParse(entry.Substring(0, colon), NumberStyles.Float, Inv, out float t) ||
                    !float.TryParse(entry.Substring(colon + 1), NumberStyles.Float, Inv, out float step))
                    return null;
                if (step <= 0f) return null;
                // Ascending by construction; a file that is not is not trusted.
                if (at.Count > 0 && t < at[at.Count - 1]) return null;
                at.Add(at.Count == 0 ? 0f : t);
                dt.Add(step);
            }
            if (at.Count == 0) return null;
            return new FlightTime.OfflineStepSchedule(at.ToArray(), dt.ToArray());
        }

        private static int Parity(string[] args)
        {
            bool useLaunch = args.Contains("--launch-estimate");
            string[] rest = args.Where(a => a != "--launch-estimate").ToArray();
            string dir = CorpusArg(rest, 0);
            int match = 0, differ = 0, skipped = 0;
            Console.WriteLine($"{"round",-52}{"source",-14}{"game",10}{"lab",10}{"lab-game",11}");
            foreach (string file in Directory.GetFiles(dir, "*.solveinput").OrderBy(f => f))
            {
                Dictionary<string, string> kv = ReadDump(file);
                float expected, step;
                string source;
                if (kv.TryGetValue("InGameEstimate", out string ig) && ig != "NaN" && ig.Length > 0)
                {
                    expected = F(kv, "InGameEstimate");
                    step = F(kv, "InGameStep");
                    source = "in-game solve";
                }
                else if (useLaunch && File.Exists(Path.ChangeExtension(file, ".result")))
                {
                    expected = F(ReadDump(Path.ChangeExtension(file, ".result")), "EstAtLaunch");
                    step = 0.1f;
                    source = "EstAtLaunch";
                    if (expected <= 0f) { skipped++; continue; }
                }
                else { skipped++; continue; }

                AmmunitionParameters ap = BuildAmmo(kv);
                FlightTime.SolveInput input = BuildInput(kv, ap, trackDiag: false);
                FlightTime.OfflineMotorScale = 1f;
                float lab = FlightTime.SolveOffline(in input, ap, step, out _);
                float d = lab - expected;
                bool ok = Math.Abs(d) <= ParityToleranceSim;
                if (ok) match++; else differ++;
                Console.WriteLine($"{Path.GetFileNameWithoutExtension(file),-52}{source,-14}" +
                                  $"{expected,10:F3}{lab,10:F3}{d,+11:+0.000;-0.000}" +
                                  (ok ? "" : "  DIFFERS"));
            }
            Console.WriteLine($"\n{match} match, {differ} differ, {skipped} without a comparable value.");
            return differ == 0 ? 0 : 1;
        }

        /// <summary>The same code on the same input should agree to rounding.</summary>
        private const float ParityToleranceSim = 0.0005f;

        /// <summary>
        /// Scores the whole corpus: every input replayed at every step size, against the flight actually flown.
        /// This is the number a model change has to move.
        /// </summary>
        /// <summary>
        /// Which LAUNCH a round came from. <c>CapturedAt</c> is written once when the run finishes, so all
        /// rounds of one flight share it and two flights of one mission do not.
        ///
        /// The key's own timestamp will NOT do: it is stamped when each round's solve was dumped, so it differs
        /// within a salvo and would break the formation test. Captures older than the field return "" and share
        /// one bucket, as they were scored before.
        /// </summary>
        private static string RunOf(Dictionary<string, string> r)
            => r.GetValueOrDefault("CapturedAt", "");

        private static int Score(string[] files, float[] steps)
        {
            var rows = new List<(string Label, float Actual, float[] Est, float Flown, float FlownEst,
                                 bool Grouped, float Launch, float Impact, string Run, string Key)>();
            // Per-round keyed output, for asking why a family's rounds disagree with each other. The table has no
            // key, so a row cannot be joined back to its capture. Written only with --csv.
            var keyed = new List<string>();
            // The first sweep column's switch ranges per round (flat distance to the ship at dive and final-flight
            // entry), to compare with the recorded stage events.
            var switchStamps = new Dictionary<string, string>();
            // offGap@step per round: the replay at the step the round flew (what the gate reads).
            var flownGaps = new Dictionary<string, string>();
            var lastSeenFlights = new Dictionary<string, string>();
            // Each replay ends where the round enters the hull, like the mod (see ReplayHull).
            // AUTOTOT_NO_HULL_ARRIVAL=1 ends it 3 u from the centre instead.
            bool useHullArrival = System.Environment.GetEnvironmentVariable("AUTOTOT_NO_HULL_ARRIVAL") != "1";
            Dictionary<string, Vector3> hullByName = useHullArrival ? HullsByTargetName(files) : null;
            var hullArrivals = new Dictionary<string, string>();
            var skipped = new List<string>();
            // Launch state the game decided after the solve, replayed as flown; see FlownRail.
            bool useFlownRail = System.Environment.GetEnvironmentVariable("AUTOTOT_NO_FLOWN_HEADING") != "1";
            var railSubs = new List<string>();
            // Surface-ship target velocity as the game moves the ship; see RoundedTargetVel.
            bool useTargetRounding = System.Environment.GetEnvironmentVariable("AUTOTOT_NO_TARGET_ROUNDING") != "1";
            var roundedKeys = new HashSet<string>();

            foreach (string file in files)
            {
                string resultFile = Path.ChangeExtension(file, ".result");
                if (!File.Exists(resultFile))
                {
                    skipped.Add($"{Path.GetFileNameWithoutExtension(file)}: no outcome recorded");
                    continue;
                }

                Dictionary<string, string> r = ReadDump(resultFile);
                string label = r.GetValueOrDefault("Label", Path.GetFileNameWithoutExtension(file));

                // Exclusions. Each makes a round unfair to score, not just inaccurate; counting it would move the
                // total for reasons unrelated to the model.
                //
                // Time compression is NOT an exclusion, on purpose. Above 10x the game enlarges its physics step,
                // but a round flown at a STEADY enlarged step replays exactly at that step. The mod is used at high
                // compression, so being right there matters.
                //
                // A step that CHANGED mid-flight is replayed from its recorded StepChanges timeline. Only captures
                // from before that recording (no timeline) are still excluded.
                float stepLo = F(r, "MinFlownStep"), stepHi = F(r, "MaxFlownStep");
                bool stepSteady = stepLo > 0f && stepHi > 0f &&
                                  Math.Abs(stepHi - stepLo) <=
                                  SteadyStepRelativeTolerance * stepHi;
                FlightTime.OfflineStepSchedule schedule =
                    stepSteady ? null : ParseStepSchedule(r.GetValueOrDefault("StepChanges", ""));
                string targetManeuver = TargetManeuverReason(r);

                string reason =
                    !B(r, "Arrived")   ? $"no arrival ({F(r, "FinalRangeM"):F0} m out)"
                  : B(r, "Retargeted") ? "seeker switched target, flight is to a different ship"
                  : I(r, "Claims") > 1 ? "several rounds shared one solver input"
                  // The solver freezes target velocity at launch, so a target that later turned or changed speed was
                  // never predictable. Counting it as model error would teach the model to chase what it cannot
                  // see. 20° and 5 kn are loose enough to ignore station-keeping wobble.
                  : targetManeuver != null ? targetManeuver
                  : (stepHi > 0f && !stepSteady && schedule == null)
                        ? $"physics step moved in flight ({stepLo:F4}s to {stepHi:F4}s) and the " +
                          "capture predates the recorded timeline, so no single step describes it"
                  : null;
                if (reason != null) { skipped.Add($"{label}: {reason}"); continue; }

                Dictionary<string, string> kv = ReadDump(file);
                AmmunitionParameters ap = BuildAmmo(kv);
                FlightTime.SolveInput input = BuildInput(kv, ap);

                // The game picks which of two fixed launchers fires after the solve, like the motor roll. So a round
                // that left a different launcher than modelled replays on the rail it flew.
                bool railSub = FlownRail(r, in input, out Vector3 flownHeading, out float modelledDeg,
                                         out float flownDeg)
                               && useFlownRail;
                if (railSub)
                {
                    input = input with
                    {
                        LaunchHeading = flownHeading,
                        // The mod builds the opening attitude from the heading, so a capture on the flown rail has
                        // both. Rebuilt with the mod's own expression.
                        Att = GameMath.QEuler(-(input.LaunchPitch >= 0f ? input.LaunchPitch : 0f),
                                              FlightTime.YawOf(flownHeading), 0f),
                    };
                    railSubs.Add($"{r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file))}: " +
                                 $"modelled {(modelledDeg + 360f) % 360f:F1} deg, flew {(flownDeg + 360f) % 360f:F1} deg");
                }

                // A capture solved before the mod rounded target velocity replays on the rounded one, so old and new
                // captures are judged on one model. See RoundedTargetVel.
                if (useTargetRounding && RoundedTargetVel(kv, r, in input, out Vector3 roundedVel))
                {
                    input = input with { TargetVel = roundedVel };
                    roundedKeys.Add(r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file)));
                }

                // M3 of docs/plans/open/model-and-launcher-audit.md: replay the Launch state the round actually
                // left. The game's once-per-frame clock ends it up to a frame after InitialFlightPhaseDuration. A replay input like the motor roll, never an estimator
                // term.
                if (UseRecordedLaunchPhase && RecordedLaunchPhase(r, out float launchPhase))
                    input = input with { InitialPhaseDur = launchPhase };

                // Replay this round's motor roll, not the 1.0 the estimator must assume.
                FlightTime.OfflineMotorScale = F(r, "MotorPerformance") > 0f
                    ? F(r, "MotorPerformance") : 1f;
                SetThrustClock(r);
                // The physics step the round flew, for the rounding and substep counterfactuals.
                FlightTime.OfflineGameStep = PrevailingFlightStep(r);

                // Sweep columns are constant-step by definition (0.1 s production included), so no schedule.
                input = input with { Hull = useHullArrival ? ReplayHull(kv, r, in input, hullByName) : null };
                float[] est = new float[steps.Length];
                for (int stepIdx = 0; stepIdx < steps.Length; stepIdx++)
                {
                    FlightTime.OfflineArrivalFlatU = -1f;
                    FlightTime.OfflineHeightAtCloseU = float.NaN;
                    est[stepIdx] = FlightTime.SolveOffline(in input, ap, steps[stepIdx],
                                                          out FlightTime.IntegratedPhases stepPhases);
                    if (stepIdx == 0)
                    {
                        string rowKey = r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file));
                        switchStamps[rowKey] =
                            stepPhases.DiveStartU.ToString("R", Inv) + "," +
                            stepPhases.FinalFlightStartU.ToString("R", Inv);
                        hullArrivals[rowKey] = (input.Hull != null ? "1" : "0") + "," +
                            (FlightTime.OfflineArrivalFlatU >= 0f
                                ? (FlightTime.OfflineArrivalFlatU * GameUnits.MetersPerUnity).ToString("R", Inv) : "") + "," +
                            (float.IsNaN(FlightTime.OfflineHeightAtCloseU) ? ""
                                : (FlightTime.OfflineHeightAtCloseU * GameUnits.MetersPerUnity).ToString("R", Inv));
                    }
                }

                // The step the round flew: its one step if steady, its recorded timeline if it has one, else blank
                // (no guessing).
                float flown = stepSteady ? stepHi
                             : (schedule != null ? schedule.MeanStep(F(r, "ActualFlight")) : 0f);
                float flownEst;
                if (schedule != null)
                {
                    FlightTime.OfflineSteps = schedule;
                    // The seed step only matters until the first schedule entry applies, but pass the round's opening
                    // step so a trace reads right.
                    flownEst = FlightTime.SolveOffline(in input, ap, schedule.Dt[0], out _);
                    FlightTime.OfflineSteps = null;
                }
                else
                {
                    flownEst = flown > 0f
                        ? FlightTime.SolveOffline(in input, ap, flown, out _) : -1f;
                }
                FlightTime.OfflineMotorScale = 1f;
                ClearThrustClock();
                if (flownEst > 0f)
                    flownGaps[r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file))] =
                        (ActualEnd(r) - flownEst).ToString("R", Inv);
                lastSeenFlights[r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file))] =
                    F(r, "ActualFlight").ToString("R", Inv);

                // Grouped rounds are scored but never mixed into the solo figure. The integrator models a lone
                // round; the formation effect is corrected on the release path. Mixing them would hide a solo
                // regression behind grouped noise and invite double-correcting.
                // Launch time: recorded on newer captures; on older ones, from the key ("...__t1975.7__3"), the
                // solve stamp a tick before launch.
                float launch = F(r, "LaunchTime");
                if (launch <= 0f) launch = LaunchTimeFromKey(
                    r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file)));

                rows.Add((label, ActualEnd(r), est, flown, flownEst, B(r, "InGroup"),
                          launch, launch + ActualEnd(r), RunOf(r),
                          r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file))));
                // The schema matters. A capture without raw Ammo.* fields replays the older law, so its gap measures
                // a path the mod no longer flies. A family scored on a mix is not scored on the shipping model:
                // usn_rim-66p reads 6.83 s on its pre-schema rounds and 0.94 s on its seven current ones.
                keyed.Add(string.Join(",",
                    r.GetValueOrDefault("Key", Path.GetFileNameWithoutExtension(file)), label,
                    ActualEnd(r).ToString("R", Inv), est[0].ToString("R", Inv),
                    (ActualEnd(r) - est[0]).ToString("R", Inv),
                    F(r, "MotorPerformance").ToString("R", Inv),
                    (B(r, "InGroup") ? "1" : "0"),
                    kv.GetValueOrDefault("CaptureSchema", "pre-schema"),
                    (railSub ? "1" : "0")));
            }

            // A missile group arrives TOGETHER: one impact time, spread-out launch times. Each round's flight
            // includes its wait for the rest, so its gap is that wait, not model error. In one 20-round salvo the
            // gap fell linearly from +72.9 s (first round) to +0.15 s (last); the mean was half the launch span.
            //
            // So a salvo is scored on its LAST-fired round (the one that waited least). The rest flew a formation,
            // not a trajectory, and are set aside.

            int waited = 0;
            // Grouped by RUN as well as label and impact time. A repeat section is identical on purpose, so rounds
            // from two launches impact at the same mission time. Without the run, the salvo test merges them into
            // one formation and drops the earlier launch.
            foreach (var salvo in rows.Where(r => r.Grouped)
                                      .GroupBy(r => (r.Label, r.Run, Key: (int)Math.Round(r.Impact / 2.0)))
                                      .ToList())
            {
                // A group of ONE is not a formation. The game makes a group for a single round of group-capable
                // ammo, so InGroup reads true while the round flies its own speed with nothing to wait for (a lone
                // wp_ss-n-19 records `GroupChanges ...:1:1:1100`, its own 1100 kn maximum). Score it as solo.
                if (salvo.Count() == 1)
                {
                    var lone = salvo.First();
                    rows[rows.IndexOf(lone)] = (lone.Label, lone.Actual, lone.Est, lone.Flown,
                                                lone.FlownEst, false, lone.Launch, lone.Impact,
                                                lone.Run, lone.Key);
                    continue;
                }
                float lastLaunch = salvo.Max(r => r.Launch);
                foreach (var r in salvo.Where(r => r.Launch < lastLaunch))
                {
                    rows.Remove(r);
                    waited++;
                }
                skipped.Add($"{salvo.Key.Label}: {salvo.Count() - 1} of {salvo.Count()} rounds waited " +
                            $"for the formation (impact ~{salvo.First().Impact:F0}s); " +
                            "scored on the last one fired");
            }

            if (rows.Count == 0)
            {
                Console.WriteLine("nothing scoreable in the corpus.");
                foreach (string sk in skipped) Console.WriteLine("  excluded  " + sk);
                return 1;
            }

            Console.WriteLine();
            Console.Write($"{"round",-26}{"actual",9}");
            foreach (float dt in steps) Console.Write($"{"offGap@" + dt.ToString("0.####", Inv),12}");
            Console.Write($"{"flown step",12}{"offGap@step",12}");
            Console.WriteLine();
            Console.WriteLine(new string('-', 59 + 12 * steps.Length));

            // The production gap convention: actual - offline estimate. Deliberately separate from index.csv's
            // actualMinusLaunchEstimate.
            foreach (var row in rows.OrderBy(r => r.Grouped).ThenBy(r => r.Label))
            {
                string name = row.Grouped ? Trim(row.Label, 22) + " [grp]" : Trim(row.Label, 25);
                Console.Write($"{name,-26}{row.Actual,8:F1}s");
                for (int k = 0; k < steps.Length; k++)
                    Console.Write(row.Est[k] > 0f ? $"{row.Actual - row.Est[k],12:+0.00;-0.00}" : $"{"failed",12}");
                Console.Write(row.Flown > 0f ? $"{row.Flown,12:F4}" : $"{"-",12}");
                Console.Write(row.FlownEst > 0f ? $"{row.Actual - row.FlownEst,12:+0.00;-0.00}" : $"{"-",12}");
                Console.WriteLine();
            }

            Console.WriteLine(new string('-', 59 + 12 * steps.Length));

            MeanRow("mean |offline gap| solo", rows.Where(r => !r.Grouped).ToList(), steps);
            var grouped = rows.Where(r => r.Grouped).ToList();
            if (grouped.Count > 0) MeanRow("mean |offline gap| grouped", grouped, steps);

            // Per-round rows LAST, so `scored` and `formation` match the verdict the table used. Written before
            // the salvo pass, they would only repeat what the capture claimed.
            string csv = System.Environment.GetEnvironmentVariable("AUTOTOT_SCORE_CSV");
            if (!string.IsNullOrEmpty(csv))
            {
                var kept = rows.ToDictionary(r => r.Key, r => r.Grouped);
                var lines = new List<string> {
                    "key,label,actualFlight,offlineEst,offGap,motor,grouped,schema,flownRail,scored,formation,targetRounded,diveStartU,finalFlightStartU,offGapAtStep,hullArrival,arrivalFlatM,heightAt202M,actualLastSeen" };
                foreach (string line in keyed)
                {
                    string k = line.Substring(0, line.IndexOf(','));
                    bool inTable = kept.TryGetValue(k, out bool grp);
                    lines.Add(line + "," + (inTable ? "1" : "0") + "," + (inTable && grp ? "1" : "0") +
                              "," + (roundedKeys.Contains(k) ? "1" : "0") +
                              "," + switchStamps.GetValueOrDefault(k, ",") +
                              "," + flownGaps.GetValueOrDefault(k, "") +
                              "," + hullArrivals.GetValueOrDefault(k, ",,") +
                              "," + lastSeenFlights.GetValueOrDefault(k, ""));
                }
                File.WriteAllLines(csv, lines);
                Console.WriteLine($"per-round rows written to {csv}");
            }

            Console.WriteLine($"\n{rows.Count} round(s) scored, {skipped.Count} excluded.");
            foreach (string sk in skipped) Console.WriteLine("  excluded  " + sk);
            Console.WriteLine(useFlownRail
                ? $"{railSubs.Count} round(s) replayed on the rail they flew, not the launcher their capture " +
                  "modelled (AUTOTOT_NO_FLOWN_HEADING=1 turns this off)."
                : "Flown-rail substitution is OFF (AUTOTOT_NO_FLOWN_HEADING=1).");
            foreach (string s in railSubs) Console.WriteLine("  flown rail  " + s);
            Console.WriteLine(useTargetRounding
                ? $"{roundedKeys.Count} older capture(s) replayed on the target velocity the game realises for a " +
                  "surface ship, rounded as the mod now rounds it (AUTOTOT_NO_TARGET_ROUNDING=1 turns this off)."
                : "Target velocity rounding is OFF (AUTOTOT_NO_TARGET_ROUNDING=1).");
            return 0;
        }

        /// <summary>Reject target motion no launch-time snapshot could predict. Rich captures check the whole
        /// target path, so a target that turns away and later resumes course is still caught. Older captures
        /// compare launch and end only.</summary>
        private static string TargetManeuverReason(Dictionary<string, string> r)
        {
            float course0 = F(r, "TargetCourseAtLaunch");
            float speed0 = F(r, "TargetSpeedAtLaunch");
            if (speed0 <= 0f) return null;

            float maxTurn = Math.Abs(DeltaAngle(course0, F(r, "TargetCourseAtEnd")));
            float maxSpeedChange = Math.Abs(F(r, "TargetSpeedAtEnd") - speed0);
            string track = r.GetValueOrDefault("FlightTrack", "");
            if (track.Length > 0)
            {
                foreach (string sample in track.Split(';'))
                {
                    string[] p = sample.Split(':');
                    if (p.Length < 15) continue;
                    if (float.TryParse(p[13], NumberStyles.Float, Inv, out float course))
                        maxTurn = Math.Max(maxTurn, Math.Abs(DeltaAngle(course0, course)));
                    if (float.TryParse(p[14], NumberStyles.Float, Inv, out float speed))
                        maxSpeedChange = Math.Max(maxSpeedChange, Math.Abs(speed - speed0));
                }
            }

            if (maxTurn > 20f)
                return $"target turned {maxTurn:F0} deg after launch, which no launch-time estimate could predict";
            if (maxSpeedChange > 5f)
                return $"target changed speed by {maxSpeedChange:F0} kn after launch";
            return null;
        }

        /// <summary>A ship's transform is within a fraction of a unit of the waterline; a target further away
        /// is not a surface ship.</summary>
        private const float SurfaceTargetMaxAbsYU = 1f;

        /// <summary>A captured target velocity further than this from the recorded course has the evasive boost
        /// in it, and rounding it would round the boosted vector.</summary>
        private const float BoostFreeCourseDeg = 1f;

        /// <summary>Time.fixedDeltaTime as GameTime.SetAdaptiveFixedDeltaTime sets it.</summary>
        private const float Step60Hz = 0.0166667f, Step30Hz = 0.0333333f;

        /// <summary>
        /// The target velocity the mod now uses, for a capture from before rounding (no TargetVelReported): a
        /// surface ship's velocity with the game's float32 rounding (GameMath.TranslateRoundedVelocity, as
        /// FlightTime.TargetMapVelocity uses it). Only when it can be done the mod's way:
        /// <list type="bullet">
        /// <item>the target is at the waterline with no vertical velocity (always true for a Vessel);</item>
        /// <item>the captured velocity is within <see cref="BoostFreeCourseDeg"/> of the recorded course, so no
        /// evasive boost is in it;</item>
        /// <item>the step is the one the target moved at for most of the flight
        /// (<see cref="PrevailingFlightStep"/>).</item>
        /// </list>
        /// False otherwise; the capture replays as recorded.
        /// </summary>
        /// <summary>
        /// Counterfactual only ("Hull arrival" in max-solo-error-below-1s.md): a target's hull length, height and beam in metres (x, y, z) from one capture's
        /// world-aligned collider bounds and course. False when the course is within 15° of a diagonal, where
        /// the two horizontal axes cannot be separated.
        /// </summary>
        private static bool RecoverHull(Dictionary<string, string> r, out Vector3 hullM)
        {
            hullM = default;
            string bounds = r.GetValueOrDefault("TargetBoundsM", "");
            if (bounds.Length == 0 || !r.ContainsKey("TargetCourseAtLaunch")) return false;
            string[] p = bounds.Split(',');
            if (p.Length != 3) return false;
            float x = float.Parse(p[0], Inv), y = float.Parse(p[1], Inv), z = float.Parse(p[2], Inv);
            if (x <= 0f || z <= 0f) return false;
            float course = F(r, "TargetCourseAtLaunch") * Mathf.Deg2Rad;
            float sinC = Mathf.Abs(Mathf.Sin(course)), cosC = Mathf.Abs(Mathf.Cos(course));
            float det = sinC * sinC - cosC * cosC;
            if (Mathf.Abs(det) < 0.5f) return false;
            float length = (x * sinC - z * cosC) / det, beam = (z * sinC - x * cosC) / det;
            if (length <= 0f || beam <= 0f) return false;
            hullM = new Vector3(Mathf.Max(length, beam), y, Mathf.Min(length, beam));
            return true;
        }

        private static string TargetNameOf(Dictionary<string, string> r)
        {
            string t = r.GetValueOrDefault("Target", "");
            int i = t.IndexOf("] ", StringComparison.Ordinal);
            return i >= 0 ? t.Substring(i + 2) : t;
        }

        /// <summary>Each target name's median recovered hull over the scored files, printed to stderr with its
        /// spread.</summary>
        private static Dictionary<string, Vector3> HullsByTargetName(string[] files)
        {
            var all = new Dictionary<string, List<Vector3>>();
            foreach (string file in files)
            {
                string res = Path.ChangeExtension(file, ".result");
                if (!File.Exists(res)) continue;
                Dictionary<string, string> r = ReadDump(res);
                if (!RecoverHull(r, out Vector3 hull)) continue;
                string name = TargetNameOf(r);
                if (!all.TryGetValue(name, out List<Vector3> list)) all[name] = list = new List<Vector3>();
                list.Add(hull);
            }
            var medians = new Dictionary<string, Vector3>();
            foreach (var entry in all)
            {
                List<Vector3> v = entry.Value;
                float Median(Func<Vector3, float> axis)
                {
                    List<float> sorted = v.Select(axis).OrderBy(q => q).ToList();
                    return sorted[sorted.Count / 2];
                }
                medians[entry.Key] = new Vector3(Median(q => q.x), Median(q => q.y), Median(q => q.z));
                Console.Error.WriteLine($"hull {entry.Key}: {v.Count} recoveries, length {v.Min(q => q.x):F1} to " +
                    $"{v.Max(q => q.x):F1} m, beam {v.Min(q => q.z):F1} to {v.Max(q => q.z):F1} m, height " +
                    $"{medians[entry.Key].y:F1} m; median {medians[entry.Key].x:F1} by {medians[entry.Key].z:F1} m");
            }
            return medians;
        }

        /// <summary>The flight a round is scored against: the recorded hit (FlightEndImpact) if present, else
        /// ActualFlight, the last frame it was seen alive (at 10x, up to a frame or two before the hit).</summary>
        internal static float ActualEnd(Dictionary<string, string> r) =>
            r.TryGetValue("FlightEndImpact", out string v) &&
            float.TryParse(v, NumberStyles.Float, Inv, out float impact) && impact >= 0f
                ? impact
                : F(r, "ActualFlight");

        /// <summary>The hull a replay ends at: the one the mod recorded (null if none). For a capture from
        /// before the hull rule, <see cref="HullBoxOf"/> (what an identified target gets); only then is
        /// <paramref name="byName"/> read.</summary>
        internal static FlightTime.HullBox ReplayHull(Dictionary<string, string> kv, Dictionary<string, string> r,
                                                      in FlightTime.SolveInput input,
                                                      Dictionary<string, Vector3> byName) =>
            kv.ContainsKey("HullSource") ? input.Hull : HullBoxOf(r, in input, byName);

        /// <summary>An old capture's hull: the target name's median hull, centred on the ship and aligned to its
        /// launch course. Null for an air target or a name with no hull.</summary>
        private static FlightTime.HullBox HullBoxOf(Dictionary<string, string> r,
                                                    in FlightTime.SolveInput input,
                                                    Dictionary<string, Vector3> byName)
        {
            if (Math.Abs(input.TargetPos.y) >= SurfaceTargetMaxAbsYU || !r.ContainsKey("TargetCourseAtLaunch"))
                return null;
            if (!byName.TryGetValue(TargetNameOf(r), out Vector3 hullM)) return null;
            float course = F(r, "TargetCourseAtLaunch") * Mathf.Deg2Rad;
            return new FlightTime.HullBox(new Vector3(Mathf.Sin(course), 0f, Mathf.Cos(course)),
                hullM.x / GameUnits.MetersPerUnity, hullM.z / GameUnits.MetersPerUnity,
                hullM.y / GameUnits.MetersPerUnity);
        }

        private static bool RoundedTargetVel(Dictionary<string, string> kv, Dictionary<string, string> r,
                                             in FlightTime.SolveInput input, out Vector3 rounded)
        {
            rounded = input.TargetVel;
            if (kv.ContainsKey("TargetVelReported") || !r.ContainsKey("TargetCourseAtLaunch")) return false;
            Vector3 v = input.TargetVel;
            if (v.y != 0f || Math.Abs(input.TargetPos.y) >= SurfaceTargetMaxAbsYU) return false;
            if (v.x * v.x + v.z * v.z < 1e-12f) return false;
            if (Math.Abs(DeltaAngle(FlightTime.YawOf(v), F(r, "TargetCourseAtLaunch"))) > BoostFreeCourseDeg)
                return false;
            rounded = GameMath.TranslateRoundedVelocity(input.TargetPos, v, PrevailingFlightStep(r));
            return true;
        }

        /// <summary>
        /// The physics step the target moved at for most of the flight: the one step if steady, else the step
        /// the timeline spent longest at (snapped to the game's value, since it is written to four places),
        /// else 1/60 s.
        ///
        /// The mod predicts this from the minute before the solve (FlightTime.PredictedPhysicsStep). An old
        /// capture has no record of that minute; in a stable session the two agree. The launch step alone is
        /// wrong: a round solved in the 30 Hz stretch after a mission load flies the rest at 60 Hz, and the
        /// same ship rounds to 1.014 of its speed at one step and 0.870 at the other.
        /// </summary>
        private static float PrevailingFlightStep(Dictionary<string, string> r)
        {
            float lo = F(r, "MinFlownStep"), hi = F(r, "MaxFlownStep");
            if (lo > 0f && hi > 0f && Math.Abs(hi - lo) <= SteadyStepRelativeTolerance * hi) return lo;
            float flight = F(r, "ActualFlight");
            string[] entries = r.GetValueOrDefault("StepChanges", "")
                                .Split(';', StringSplitOptions.RemoveEmptyEntries);
            var spans = new Dictionary<float, float>();
            for (int i = 0; i < entries.Length; i++)
            {
                string[] p = entries[i].Split(':');
                if (p.Length != 2 || !float.TryParse(p[0], NumberStyles.Float, Inv, out float at) ||
                    !float.TryParse(p[1], NumberStyles.Float, Inv, out float step) || step <= 0f)
                    continue;
                float until = flight;
                if (i + 1 < entries.Length)
                {
                    string[] q = entries[i + 1].Split(':');
                    if (q.Length == 2 && float.TryParse(q[0], NumberStyles.Float, Inv, out float next))
                        until = Math.Min(next, flight);
                }
                if (i == 0) at = 0f;   // the first entry is the step the round was first seen at
                float snapped = Math.Abs(step - Step60Hz) < 5e-5f ? Step60Hz
                              : Math.Abs(step - Step30Hz) < 5e-5f ? Step30Hz : step;
                spans[snapped] = spans.GetValueOrDefault(snapped) + Math.Max(0f, until - at);
            }
            if (spans.Count > 0) return spans.OrderByDescending(e => e.Value).First().Key;
            return lo > 0f ? lo : Step60Hz;
        }

        /// <summary>
        /// Modelled and flown launch headings differing by more than this means the round left a different
        /// fixed launcher. Of 217 fixed-rail, non-vertical captures, 192 agree within 0.05°, seven wp_ss-n-3
        /// rounds differ by a steady 2.5°, and 18 usn_rgm-84d rounds by 180°, with nothing between. The 2.5° is
        /// a separate question and stays below this line on purpose.
        /// </summary>
        private const float DifferentLauncherDeg = 90f;

        /// <summary>Above this pitch at t = 0 the round is leaving a vertical cell; its heading says nothing
        /// about a rail.</summary>
        private const float VerticalLaunchPitchDeg = 75f;

        /// <summary>
        /// The heading a round actually left on (first FlightTrack sample; pitch and heading are fields six and
        /// seven), when it differs from the capture's LaunchHeading by more than
        /// <see cref="DifferentLauncherDeg"/>. A ship with two opposed fixed launchers for one ammo can fire from
        /// the other canister after the solve, and captures before e90c13f recorded the canister the solve named.
        /// False for a trainable mount (zero heading), a vertical launch, no track, or a round that flew the
        /// modelled rail. See docs/plans/done/2026-09-13-launcher-pick-by-arc.md.
        /// </summary>
        private static bool FlownRail(Dictionary<string, string> r, in FlightTime.SolveInput input,
                                      out Vector3 flown, out float modelledDeg, out float flownDeg)
        {
            flown = Vector3.zero; modelledDeg = 0f; flownDeg = 0f;
            Vector3 modelled = input.LaunchHeading;
            if (modelled.x * modelled.x + modelled.z * modelled.z < 1e-8f) return false;
            string track = r.GetValueOrDefault("FlightTrack", "");
            int end = track.IndexOf(';');
            string[] p = (end >= 0 ? track.Substring(0, end) : track).Split(':');
            if (p.Length < 7
                || !float.TryParse(p[5], NumberStyles.Float, Inv, out float pitch0)
                || !float.TryParse(p[6], NumberStyles.Float, Inv, out flownDeg)
                || pitch0 > VerticalLaunchPitchDeg)
                return false;
            modelledDeg = FlightTime.YawOf(modelled);
            if (Math.Abs(DeltaAngle(modelledDeg, flownDeg)) <= DifferentLauncherDeg) return false;
            float rad = flownDeg * Mathf.Deg2Rad;
            flown = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            return true;
        }

        private static void MeanRow(string label,
            List<(string Label, float Actual, float[] Est, float Flown, float FlownEst, bool Grouped,
                  float Launch, float Impact, string Run, string Key)> rows,
            float[] steps)
        {
            if (rows.Count == 0) return;
            Console.Write($"{label + " (" + rows.Count + ")",-26}{"",9}");
            for (int k = 0; k < steps.Length; k++)
            {
                var valid = rows.Where(r => r.Est[k] > 0f).ToList();
                Console.Write(valid.Count > 0
                    ? $"{valid.Average(r => Math.Abs(r.Est[k] - r.Actual)),12:F2}"
                    : $"{"-",12}");
            }
            var flownRows = rows.Where(r => r.FlownEst > 0f).ToList();
            Console.Write(flownRows.Count > 0
                ? $"{"",12}{flownRows.Average(r => Math.Abs(r.FlownEst - r.Actual)),12:F2}"
                : $"{"",12}{"-",12}");
            Console.WriteLine();
        }

        /// <summary>
        /// The mission time from a corpus key ending "__t&lt;time&gt;__&lt;seq&gt;". Zero for older keys.
        /// </summary>
        private static float LaunchTimeFromKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0f;
            foreach (string part in key.Split(new[] { "__" }, StringSplitOptions.None))
                if (part.Length > 1 && part[0] == 't' &&
                    float.TryParse(part.Substring(1), System.Globalization.NumberStyles.Float, Inv,
                                   out float t))
                    return t;
            return 0f;
        }

        /// <summary>Signed smallest angle between two compass headings, in degrees.</summary>
        private static float DeltaAngle(float a, float b)
        {
            float d = (b - a) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }

        private static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "~";
    }
}
