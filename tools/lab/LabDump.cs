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
    /// The capture format: reading a solver-input dump back into AmmunitionParameters and a
    /// SolveInput, including the reconstruction of fields older captures lack.
    /// </summary>
    internal static partial class Program
    {
        private static Dictionary<string, string> ReadDump(string file)
        {
            var kv = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string raw in File.ReadAllLines(file))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                int eq = line.IndexOf('=');
                if (eq < 0) continue;
                kv[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            return kv;
        }

        /// <summary>
        /// Rebuilds the ammunition object field by field. The game fills it from an ini, and there is no
        /// constructor that takes values.
        /// </summary>
        private static AmmunitionParameters BuildAmmo(Dictionary<string, string> kv)
        {
            var ap = new AmmunitionParameters();
            Type t = typeof(AmmunitionParameters);

            // MinVelocity is not stored. The game computes min(_maxVelocityInKnots * 0.33, 600), so setting the
            // max speed reproduces it. The dump records it anyway, and the check below compares the two.
            SetMember(t, ap, "LiftFactor", F(kv, "Ammo.LiftFactor"));
            SetMember(t, ap, "_acceleration", F(kv, "Ammo.Acceleration"));
            SetMember(t, ap, "_accelerationTime", F(kv, "Ammo.AccelerationTime"));
            SetMember(t, ap, "_sustainerBurnAcceleration", F(kv, "Ammo.SustainerBurnAcceleration"));
            SetMember(t, ap, "_sustainerBurnTime", F(kv, "Ammo.SustainerBurnTime"));
            SetMember(t, ap, "_maxVelocityInKnots", F(kv, "Ammo.MaxVelocityInKnots"));

            // Kinematics is derived too: the ini holds a nullable bool, and only an explicit true gives Full.
            string kin = kv.GetValueOrDefault("Ammo.Kinematics", "None");
            SetMember(t, ap, "_useKinematics", (bool?)(kin == "Full"));

            if (kv.ContainsKey("Ammo.TerminalAltRaw"))
                SetMember(t, ap, "_terminalAltUnity", F(kv, "Ammo.TerminalAltRaw"));
            if (kv.ContainsKey("Ammo.TerminalAltMode"))
                SetMember(t, ap, "_terminalAltMode", kv["Ammo.TerminalAltMode"]);
            if (kv.ContainsKey("Ammo.LoftToSkim"))
                SetMember(t, ap, "_loftToSkim", B(kv, "Ammo.LoftToSkim"));
            if (kv.ContainsKey("Ammo.TargetType"))
                SetMember(t, ap, "_targetType", kv["Ammo.TargetType"]);
            if (kv.ContainsKey("Ammo.PerformsSlightBallisticInitialFlight"))
                SetMember(t, ap, "_performsSlightBallisticInitialFlight",
                    B(kv, "Ammo.PerformsSlightBallisticInitialFlight"));
            if (kv.ContainsKey("Ammo.TerminalPopUpDist"))
                SetMember(t, ap, "_terminalPopUpDist", F(kv, "Ammo.TerminalPopUpDist"));
            if (kv.ContainsKey("Ammo.TerminalPopUpHeight"))
                SetMember(t, ap, "_terminalPopUpHeight", F(kv, "Ammo.TerminalPopUpHeight"));
            if (kv.ContainsKey("Ammo.TerminalPopUpAngle"))
                SetMember(t, ap, "_terminalPopUpAngle", F(kv, "Ammo.TerminalPopUpAngle"));
            if (kv.ContainsKey("Ammo.TerminalVerticalTurnRate"))
                SetMember(t, ap, "_terminalVerticalTurnRate", F(kv, "Ammo.TerminalVerticalTurnRate"));

            // Captures from before the optimized loft altitude was recorded can still replay. These are the
            // ammo inputs SearchOptimalLoftAltitude and BuildAltitudeNodes read, rebuilt from values in the dump.
            // No measured outcome is used.
            if (!B(kv, "NonKin") && B(kv, "Lofting"))
            {
                SetMember(t, ap, "_ammunitionFileName", kv.GetValueOrDefault("AmmoLabel", ""));
                bool optimizeLoft = kv.ContainsKey("Ammo.OptimizeLoftAlt")
                    ? B(kv, "Ammo.OptimizeLoftAlt")
                    // The ini default is true. A new-format RIM-174B capture confirms that family uses it: the long
                    // shot resolves near the ceiling, the short one to 0.5 u. Treating legacy RIMs as false made
                    // the short capture replay a 499 u loft it never flew.
                    : true;
                SetMember(t, ap, "_optimizeLoftAlt", optimizeLoft);
                SetMember(t, ap, "_maxLoftAltUnity", F(kv, "LoftAlt"));
                // Unless the 90° high-ballistic boost was selected, BoostClimbDeg IS the loaded MaxLoftAngle, which
                // beats a hand-edited backfill. Catches rim-174b: its capture says boost 80, highBallistic false,
                // but the backfill wrongly assigned the default 30°.
                float maxLoftAngle = !B(kv, "IsHighBallisticLofter") && F(kv, "BoostClimbDeg") > 0f
                    ? F(kv, "BoostClimbDeg") : TanToDegrees(F(kv, "LoftClimbTan"));
                SetMember(t, ap, "_maxLoftAngle", maxLoftAngle);
                float descentAngle = F(kv, "LoftDescentTan") > 0f
                    ? TanToDegrees(F(kv, "LoftDescentTan")) : F(kv, "DescentDeg");
                SetMember(t, ap, "_finalFlightPhaseMaxAngle", descentAngle);
                SetMember(t, ap, "_ballisticLoft", B(kv, "BallisticLoft"));
                SetMember(t, ap, "_maxFlightTime", F(kv, "MaxFlight"));
                SetMember(t, ap, "_terminalLoft", B(kv, "IsTerminalLoft"));
                SetMember(t, ap, "_terminalApproachDist", F(kv, "TermDist"));
                // In these old dumps TermAlt is ResolveStageProfile's fallback, not always the raw field. A
                // non-terminal-loft round with no final-flight leg and TermAlt equal to its loft ceiling (rim-174b)
                // had TerminalAlt unset. Using the fallback would invent a second climb and cut the Kappa waypoint.
                bool rawTerminalAltUnset = !B(kv, "IsTerminalLoft") &&
                    F(kv, "FinalFlightDist") <= 0f &&
                    Mathf.Abs(F(kv, "TermAlt") - F(kv, "LoftAlt")) <
                    SerializedValueTolerance;
                if (!kv.ContainsKey("Ammo.TerminalAltRaw"))
                    SetMember(t, ap, "_terminalAltUnity",
                        rawTerminalAltUnset ? -1f : F(kv, "TermAlt"));
                SetMember(t, ap, "_finalFlightPhaseDistToTargetUnity",
                    F(kv, "FinalFlightDist"));
                SetMember(t, ap, "_finalFlightPhaseAltUnity", F(kv, "FinalFlightAlt"));
                SetMember(t, ap, "_seaSkimmingStartDistToTargetUnity",
                    F(kv, "LoftEntryDist"));
                SetMember(t, ap, "_seaSkimmingAltUnity", F(kv, "CruiseAlt"));
                SetMember(t, ap, "_maxLoftVelocityInKnots", F(kv, "LoftVelKn"));
                SetMember(t, ap, "_terminalVelocityInKnots", F(kv, "TermVelKn"));
            }

            float expected = F(kv, "Ammo.MinVelocity");
            if (expected > 0f &&
                Mathf.Abs(ap.MinVelocity - expected) > SerializedValueTolerance)
                throw new InvalidOperationException(
                    $"rebuilt ammunition disagrees with the dump: MinVelocity {ap.MinVelocity} " +
                    $"but the game logged {expected}");

            return ap;
        }

        private static void SetMember(Type t, object target, string name, object value)
        {
            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            FieldInfo f = t.GetField(name, Any);
            if (f != null) { f.SetValue(target, Coerce(value, f.FieldType)); return; }

            PropertyInfo p = t.GetProperty(name, Any);
            if (p != null && p.CanWrite) { p.SetValue(target, Coerce(value, p.PropertyType)); return; }

            // A backing field is still writable even when the property is get-only.
            FieldInfo backing = t.GetField($"<{name}>k__BackingField", Any);
            if (backing != null) { backing.SetValue(target, Coerce(value, backing.FieldType)); return; }

            throw new InvalidOperationException($"AmmunitionParameters has no writable member '{name}'");
        }

        /// <summary>Convert.ChangeType cannot target Nullable&lt;T&gt;, which _useKinematics is.</summary>
        private static object Coerce(object value, Type target)
        {
            Type inner = Nullable.GetUnderlyingType(target);
            if (inner != null) return value == null ? null : Convert.ChangeType(value, inner);
            if (target.IsEnum && value is string text) return Enum.Parse(target, text, true);
            return Convert.ChangeType(value, target);
        }

        private static float TanToDegrees(float tangent) =>
            Mathf.Atan(tangent) * Mathf.Rad2Deg;

        /// <summary>
        /// Recreate the launch-time TuneWaypoints result for the few old SAM captures whose loft angles were
        /// backfilled from their INIs. New captures carry ConfiguredLoftAlt and resolved AltNodes and skip this.
        /// </summary>
        private static void RetuneLegacyLoft(Dictionary<string, string> kv,
                                             AmmunitionParameters ap)
        {
            if (kv.ContainsKey("ConfiguredLoftAlt") ||
                B(kv, "NonKin") || !B(kv, "Lofting"))
                return;

            Type ms = typeof(Missile).Assembly.GetType(FlightTime.MissileSimulatorType);
            const BindingFlags FStatic = BindingFlags.Public | BindingFlags.NonPublic |
                                         BindingFlags.Static;
            MethodInfo search = ms?.GetMethod(FlightTime.OptimalLoftMethodName, FStatic);
            if (search == null)
                throw new InvalidOperationException("game optimized-loft surface is unavailable");

            Vector3 launchPos = V3(kv, "Pos");
            Vector3 targetPos = V3(kv, "TargetPos");
            Vector3 targetVel = V3(kv, "TargetVel");
            float configured = F(kv, "LoftAlt");
            float floor = Mathf.Max(Mathf.Max(launchPos.y, 0f), F(kv, "TargetAlt0"));
            float resolved = (float)search.Invoke(null, new object[]
            {
                ap, launchPos, targetPos, targetVel, F(kv, "VelKnots"), B(kv, "IsAir"),
                F(kv, "DragFactor"), floor, configured
            });
            resolved = Mathf.Clamp(resolved, floor, configured);

            // The model's copy of BuildAltitudeNodes (identical to the game's, per nodecheck), so legacy captures
            // replay on 0.9.0 DLLs, which lack the 6-parameter method.
            var nodes = FlightTime.AltitudeNodes(ap, Mathf.Max(launchPos.y, 0f), F(kv, "TargetAlt0"),
                                                 F(kv, "FlatDistTotal"), resolved, out float loftEndFlat);
            if (nodes == null || nodes.Count < FlightTime.SampledCurveMinimumNodeCount)
                throw new InvalidOperationException("no optimized loft nodes for this capture");

            kv["ConfiguredLoftAlt"] = configured.ToString("R", Inv);
            kv["LoftAlt"] = resolved.ToString("R", Inv);
            kv["KappaEndFlat"] = loftEndFlat.ToString("R", Inv);
            kv["AltNodes"] = string.Join(";", nodes.Select(n =>
                n.x.ToString("R", Inv) + "," + n.y.ToString("R", Inv)));
        }

        /// <summary>
        /// Recompute the descent angle as ResolveStageProfile does, for a capture with the raw ammo angle. Older
        /// captures keep their derived value. Same rule as the raw terminal-altitude fields: read a raw field if
        /// present, never backfill a default.
        /// </summary>
        private static float CandidateDescentDeg(Dictionary<string, string> kv)
        {
            float recorded = F(kv, "DescentDeg");
            if (!kv.ContainsKey("Ammo.SeaSkimmingMaxDescentAngle")) return recorded;
            if (F(kv, "FinalFlightDist") > 0f) return recorded;
            float seaSkim = F(kv, "Ammo.SeaSkimmingMaxDescentAngle");
            return seaSkim > FlightTime.SetAngleEpsilonDeg ? seaSkim : recorded;
        }

        /// <summary>
        /// The seeker range that opens and closes the drag brake, as in
        /// FlightTime.Integrator.ResolveSeekerBrakeRange. A recorded value is used as is. A capture with the raw
        /// ammo fields is recomputed from them, so the stored corpus can be scored on this rule. Anything older
        /// returns -1 and replays the altitude gate it was flown with.
        /// </summary>
        private static float SeekerBrakeRange(Dictionary<string, string> kv)
        {
            // Some early captures recorded 0 for "no window", which now means "unknown". Both fall back to the
            // altitude gate, so no stored round changes behaviour.
            if (kv.ContainsKey("SeekerBrakeRange")) return F(kv, "SeekerBrakeRange");
            if (!kv.ContainsKey("Ammo.TargetMemory") ||
                !kv.ContainsKey("Ammo.MidCourseCorrection") ||
                !kv.ContainsKey("Ammo.GuidanceType") ||
                !kv.ContainsKey("Ammo.SeekerActiveRange")) return 0f;
            if (B(kv, "Ammo.TargetMemory")) return FlightTime.NoSeekerBrakeWindow;
            // AmmunitionParameters: only RadioCommand and Datalink set AllowsLauncherGuidance.
            string mcc = kv.GetValueOrDefault("Ammo.MidCourseCorrection", "");
            if (mcc != "RadioCommand" && mcc != "Datalink") return FlightTime.NoSeekerBrakeWindow;
            if (kv.GetValueOrDefault("Ammo.GuidanceType", "") == "None") return FlightTime.NoSeekerBrakeWindow;
            float range = Mathf.Max(F(kv, "Ammo.SeekerActiveRange"), F(kv, "Ammo.SeekerPassiveRange"));
            return range > 0f ? range : FlightTime.NoSeekerBrakeWindow;
        }

        /// <summary>
        /// What the stage switches are measured to, as in the mod's setup. A recorded value is used as is. An
        /// older capture derives it from raw fields with FlightTime.ResolveSwitchTarget, and uses the older rule
        /// if a field the lead reads is missing (every capture before rich-flight-v3). AUTOTOT_NO_LEAD_SWITCH=1
        /// turns it off for an A/B.
        /// </summary>
        private static FlightTime.SwitchTarget StageSwitchTargetOf(Dictionary<string, string> kv)
        {
            if (System.Environment.GetEnvironmentVariable("AUTOTOT_NO_LEAD_SWITCH") == "1")
                return FlightTime.SwitchTarget.ShipCentre;
            if (kv.TryGetValue("StageSwitchTarget", out string recorded))
                return System.Enum.Parse<FlightTime.SwitchTarget>(recorded);
            if (!kv.ContainsKey("Ammo.MaxLoftAltUnity") ||
                !kv.ContainsKey("Ammo.FinalFlightPhaseMaxAngle") ||
                !kv.ContainsKey("Ammo.MidCourseCorrection")) return FlightTime.SwitchTarget.ShipCentre;
            // Older captures do not say whether the target was airborne. All were fired at ships, recorded within a
            // unit of the sea.
            bool airTarget = Mathf.Abs(V3(kv, "TargetPos").y) >= 1f;
            // AmmunitionParameters: only RadioCommand and Datalink set AllowsLauncherGuidance.
            string mcc = kv["Ammo.MidCourseCorrection"];
            return FlightTime.ResolveSwitchTarget(airTarget, B(kv, "Ammo.ForceDirectPoint"),
                                                  mcc == "RadioCommand" || mcc == "Datalink",
                                                  dragBound: true);
        }

        /// <summary>The seeker lock range, recorded or recomputed from the raw seeker fields.</summary>
        private static float SeekerLockRangeOf(Dictionary<string, string> kv)
        {
            if (kv.ContainsKey("SeekerLockRange")) return F(kv, "SeekerLockRange");
            return FlightTime.ResolveSeekerLockRange(
                kv.GetValueOrDefault("Ammo.GuidanceType", "None") == "None",
                F(kv, "Ammo.SeekerActiveRange"), F(kv, "Ammo.SeekerPassiveRange"));
        }

        private static FlightTime.SolveInput BuildInput(Dictionary<string, string> kv,
                                                        AmmunitionParameters ap,
                                                        bool trackDiag = false)
        {
            RetuneLegacyLoft(kv, ap);
            bool hasRawTerminal = kv.ContainsKey("Ammo.TerminalAltRaw") &&
                                  kv.ContainsKey("Ammo.TargetType");
            float configuredLoft = kv.ContainsKey("ConfiguredLoftAlt")
                ? F(kv, "ConfiguredLoftAlt") : F(kv, "LoftAlt");
            bool legacyRawTerminalUnset = !B(kv, "IsTerminalLoft") &&
                F(kv, "FinalFlightDist") <= 0f &&
                Mathf.Abs(F(kv, "TermAlt") - configuredLoft) < SerializedValueTolerance;
            bool terminalLinear = kv.ContainsKey("TerminalLinear")
                ? B(kv, "TerminalLinear")
                : !B(kv, "NonKin") && !B(kv, "IsTerminalLoft") && !B(kv, "IsAir") &&
                  F(kv, "TermDist") > 0f && (hasRawTerminal || legacyRawTerminalUnset);
            float descentDeg = CandidateDescentDeg(kv);
            float termAlt = kv.ContainsKey("TerminalEndAlt")
                ? F(kv, "TerminalEndAlt")
                : hasRawTerminal && terminalLinear
                    ? FlightTime.ResolveKinematicTerminalEndAlt(ap, F(kv, "TargetAlt0"))
                    : terminalLinear && legacyRawTerminalUnset
                        ? F(kv, "TargetAlt0")
                        : F(kv, "TermAlt");
            // The game's terminal delay: TerminalDelay, or 0.8 of the time to fly the minimum launch range. Captures
            // before TerminalDelaySec have neither; an enriched copy may add both fields.
            float terminalDelay = kv.ContainsKey("Ammo.TerminalDelay") ? F(kv, "Ammo.TerminalDelay") : -1f;
            float terminalDelaySec = kv.ContainsKey("TerminalDelaySec") ? F(kv, "TerminalDelaySec")
                : terminalDelay >= 0f ? terminalDelay
                : kv.ContainsKey("Ammo.MinLaunchRangeInMiles") && F(kv, "MaxVelKn") > 0f
                    ? 0.8f * 3600f * F(kv, "Ammo.MinLaunchRangeInMiles") / F(kv, "MaxVelKn") : 0f;
            return new FlightTime.SolveInput
            {
                AltNodes = Nodes(kv, "AltNodes"),
                AmmoLabel = kv.GetValueOrDefault("AmmoLabel", ""),
                BoostClimbDeg = F(kv, "BoostClimbDeg"),
                DecelRate = F(kv, "DecelRate"),
                DescentDeg = descentDeg,
                DescentOnsetDeg = F(kv, "DescentOnsetDeg"),
                DragFactor = F(kv, "DragFactor"),
                CruiseAlt = F(kv, "CruiseAlt"),
                FinalFlightAlt = F(kv, "FinalFlightAlt"),
                FinalFlightDist = F(kv, "FinalFlightDist"),
                FinalDist = F(kv, "FinalDist"),
                FlatDistTotal = F(kv, "FlatDistTotal"),
                InitialPhaseDur = F(kv, "InitialPhaseDur"),
                PerformsSlightBallisticInitialFlight = kv.ContainsKey("PerformsSlightBallisticInitialFlight")
                    ? B(kv, "PerformsSlightBallisticInitialFlight") : false,
                IsAir = B(kv, "IsAir"),
                IsHighBallisticLofter = B(kv, "IsHighBallisticLofter"),
                IsTerminalLoft = B(kv, "IsTerminalLoft"),
                LaunchPitch = F(kv, "LaunchPitch"),
                ConfiguredLoftAlt = kv.ContainsKey("ConfiguredLoftAlt")
                    ? F(kv, "ConfiguredLoftAlt") : F(kv, "LoftAlt"),
                LoftAlt = F(kv, "LoftAlt"),
                LoftEntryDist = F(kv, "LoftEntryDist"),
                LoftSpeedHoldDist = F(kv, "LoftSpeedHoldDist"),
                SeekerBrakeRangeU = SeekerBrakeRange(kv),
                LoftVelKn = F(kv, "LoftVelKn"),
                BallisticLoft = B(kv, "BallisticLoft"),
                LoftClimbTan = F(kv, "LoftClimbTan"),
                LoftDescentTan = F(kv, "LoftDescentTan"),
                LaunchAltU = F(kv, "LaunchAltU"),
                Lofting = B(kv, "Lofting"),
                MaxFlight = F(kv, "MaxFlight"),
                MaxVelKn = F(kv, "MaxVelKn"),
                NonKin = B(kv, "NonKin"),
                TargetAlt0 = F(kv, "TargetAlt0"),
                TargetPos = V3(kv, "TargetPos"),
                TargetVel = V3(kv, "TargetVel"),
                // Older captures solved on the reported velocity, so TargetVel is the reported value. score rounds
                // TargetVel later, not this.
                TargetVelReported = kv.ContainsKey("TargetVelReported")
                    ? V3(kv, "TargetVelReported") : V3(kv, "TargetVel"),
                StageSwitchTarget = StageSwitchTargetOf(kv),
                SeekerLockRangeU = SeekerLockRangeOf(kv),
                LeadLoftAltU = kv.ContainsKey("LeadLoftAlt")
                    ? F(kv, "LeadLoftAlt") : F(kv, "Ammo.MaxLoftAltUnity"),
                LeadFinalAngleDeg = kv.ContainsKey("LeadFinalAngle")
                    ? F(kv, "LeadFinalAngle") : F(kv, "Ammo.FinalFlightPhaseMaxAngle"),
                TerminalLinear = terminalLinear,
                TermAlt = termAlt,
                TermDist = F(kv, "TermDist"),
                TermVelKn = F(kv, "TermVelKn"),
                TerminalPopUpEnabled = kv.ContainsKey("TerminalPopUpEnabled") && B(kv, "TerminalPopUpEnabled"),
                TerminalPopUpDist = kv.ContainsKey("TerminalPopUpDist") ? F(kv, "TerminalPopUpDist") : 0f,
                TerminalPopUpHeight = kv.ContainsKey("TerminalPopUpHeight") ? F(kv, "TerminalPopUpHeight") : 0f,
                TerminalPopUpAngle = kv.ContainsKey("TerminalPopUpAngle") ? F(kv, "TerminalPopUpAngle") : 60f,
                TerminalVerticalTurnRate = kv.ContainsKey("TerminalVerticalTurnRate")
                    ? F(kv, "TerminalVerticalTurnRate") : F(kv, "TurnRateBase"),
                TerminalDelaySec = terminalDelaySec,
                // The recorded hull. Older captures have no HullSource; score and pathcmp give them the target
                // name's median hull (see ReplayHull).
                Hull = kv.ContainsKey("HullLengthU")
                    ? new FlightTime.HullBox(V3(kv, "HullAxis"), F(kv, "HullLengthU"), F(kv, "HullBeamU"),
                                             F(kv, "HullHeightU"))
                    : null,
                HullSource = kv.GetValueOrDefault("HullSource", ""),
                TrackDiag = trackDiag,   // off unless the trace command asked
                TurnRate = F(kv, "TurnRate"),
                ToBearingTurnRate = F(kv, "ToBearingTurnRate"),
                TurnRateBase = F(kv, "TurnRateBase"),
                TurnDerateThresholdKn = F(kv, "TurnDerateThresholdKn"),
                Att = Q(kv, "Att"),
                LaunchHeading = V3(kv, "LaunchHeading"),
                Pos = V3(kv, "Pos"),
                KappaEndFlat = F(kv, "KappaEndFlat"),
                VelKnots = F(kv, "VelKnots"),
                Legs = Legs(kv),
                // Every recorded target is a ship, so GroupSize alone decides leadership.
                GroupLeader = F(kv, "Ammo.MaxGroupSize") > 1f
            };
        }

        /// <summary>Raw fields Missile.CreateWaypointConfigs reads. A capture missing any of them flies the older
        /// altitude law.</summary>
        private static readonly string[] RouteFields =
        {
            "Ammo.MaxLoftAltUnity", "Ammo.MaxLoftAngle", "Ammo.LoftToSkim",
            "Ammo.SeaSkimmingStartDistToTargetUnity", "Ammo.SeaSkimmingAltUnity",
            "Ammo.SeaSkimmingMaxDescentAngle", "Ammo.FinalFlightPhaseDistToTargetUnity",
            "Ammo.FinalFlightPhaseAltUnity", "Ammo.FinalFlightPhaseMaxAngle",
            "Ammo.TerminalApproachDist", "Ammo.TerminalAltRaw", "Ammo.TerminalLoft",
            "Ammo.TerminalDiveDistance", "Ammo.TargetType", "Ammo.TerrainFollowFlight",
        };

        /// <summary>Rebuild the waypoint route as the mod's setup does. The capture does not record whether the
        /// target was airborne, so an AAW round stands in for that test (every non-kinematic round in the corpus
        /// was fired at a ship).</summary>
        private static FlightTime.WaypointLeg[] Legs(Dictionary<string, string> kv)
        {
            if (RouteFields.Any(k => !kv.ContainsKey(k))) return null;
            if (!B(kv, "NonKin") || B(kv, "IsTerminalLoft") || kv["Ammo.TargetType"] == "AAW")
                return null;
            FlightTime.WaypointLeg[] legs = FlightTime.BuildNonKinLegs(
                F(kv, "FlatDistTotal"), F(kv, "TargetAlt0"),
                F(kv, "Ammo.MaxLoftAltUnity"), F(kv, "Ammo.MaxLoftAngle"), B(kv, "Ammo.LoftToSkim"),
                F(kv, "Ammo.SeaSkimmingStartDistToTargetUnity"), F(kv, "Ammo.SeaSkimmingAltUnity"),
                F(kv, "Ammo.SeaSkimmingMaxDescentAngle"),
                F(kv, "Ammo.FinalFlightPhaseDistToTargetUnity"), F(kv, "Ammo.FinalFlightPhaseAltUnity"),
                F(kv, "Ammo.FinalFlightPhaseMaxAngle"),
                F(kv, "Ammo.TerminalApproachDist"), F(kv, "Ammo.TerminalAltRaw"),
                B(kv, "Ammo.TerminalLoft"), F(kv, "Ammo.TerminalDiveDistance"),
                kv.ContainsKey("TerminalPopUpEnabled") && B(kv, "TerminalPopUpEnabled"),
                kv.ContainsKey("TerminalPopUpDist") ? F(kv, "TerminalPopUpDist") : 0f,
                B(kv, "Ammo.TerrainFollowFlight"),
                // Every recorded target is a ship, so GroupSize alone decides leadership.
                F(kv, "Ammo.MaxGroupSize") > 1f && kv.ContainsKey("Ammo.GroupLeaderAltUnity")
                    ? F(kv, "Ammo.GroupLeaderAltUnity") : -1f);
            // A v3 capture records the route the mod built. They must agree, or the replay is not replaying what
            // the round was solved with.
            if (kv.TryGetValue("WaypointLegs", out string recorded) && legs != null)
            {
                string rebuilt = string.Join(";", legs.Select(l => l.ToString()));
                if (rebuilt != recorded)
                    Console.Error.WriteLine($"route mismatch {kv.GetValueOrDefault("Key", "?")}: " +
                                            $"game {recorded} lab {rebuilt}");
            }
            return legs;
        }

        private static float F(Dictionary<string, string> kv, string k) =>
            kv.TryGetValue(k, out string v) && v.Length > 0 ? float.Parse(v, Inv) : 0f;

        private static int I(Dictionary<string, string> kv, string k) =>
            kv.TryGetValue(k, out string v) && v.Length > 0 ? int.Parse(v, Inv) : 0;

        private static bool B(Dictionary<string, string> kv, string k) =>
            kv.TryGetValue(k, out string v) && v == "true";

        private static Vector3 V3(Dictionary<string, string> kv, string k)
        {
            string[] p = kv.GetValueOrDefault(k, "0,0,0").Split(',');
            return new Vector3(float.Parse(p[0], Inv), float.Parse(p[1], Inv), float.Parse(p[2], Inv));
        }

        private static Quaternion Q(Dictionary<string, string> kv, string k)
        {
            string[] p = kv.GetValueOrDefault(k, "0,0,0,1").Split(',');
            return new Quaternion(float.Parse(p[0], Inv), float.Parse(p[1], Inv),
                                  float.Parse(p[2], Inv), float.Parse(p[3], Inv));
        }

        private static Vector2[] Nodes(Dictionary<string, string> kv, string k)
        {
            string v = kv.GetValueOrDefault(k, "");
            if (string.IsNullOrEmpty(v)) return null;
            return v.Split(';').Select(pair =>
            {
                string[] p = pair.Split(',');
                return new Vector2(float.Parse(p[0], Inv), float.Parse(p[1], Inv));
            }).ToArray();
        }
    }
}
