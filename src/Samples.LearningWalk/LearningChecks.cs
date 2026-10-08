using System.Security.Cryptography;

namespace Samples.LearningWalk;

internal static class LearningChecks
{
    internal static void Run(string output, List<VerificationCheck> checks)
    {
        void Check(string name, bool passed, string detail)
        {
            checks.Add(new(name, passed, detail));
            if (!passed) throw new InvalidOperationException(name);
        }
        static bool Rejected(Action action, string code)
        {
            try { action(); }
            catch (LearningException error) { return error.Code == code; }
            return false;
        }
        static LearningEnvironment Complete(int seed, string instruction, bool correct,
            int goalSteps = LearningEnvironment.DefaultGoalSteps, int horizon = LearningEnvironment.DefaultHorizon)
        {
            var game = new LearningEnvironment();
            game.Reset(seed, instruction, horizon, goalSteps);
            while (!game.Done)
            {
                var observation = game.Observation!;
                int action = instruction == LearningEnvironment.RightInstruction
                    ? (observation.RemainingXRaw > 0 ? 1 : 0) : 0;
                game.Step(correct ? action : instruction == LearningEnvironment.RightInstruction ? 0 : 1);
            }
            return game;
        }

        var environment = new LearningEnvironment();
        Check("reset-required", Rejected(() => environment.Step(0), "RESET_REQUIRED"), "step cannot execute before a reset.");
        var first = environment.Reset(17, LearningEnvironment.RightInstruction);
        var initialSave = environment.SaveGame();
        Check("seed-reset-reproducible", first == environment.Reset(17, LearningEnvironment.RightInstruction)
            && initialSave.AsSpan().SequenceEqual(environment.SaveGame()), "Same seed reproduces all raw observations and complete physics bytes.");
        var paired = environment.Reset(17, LearningEnvironment.WaitInstruction);
        Check("paired-observations-only-instruction-differs", first == (paired with { Instruction = first.Instruction })
            && initialSave.AsSpan().SequenceEqual(environment.SaveGame()), "Target and remaining distance are a common marker; task identity is not encoded in physics.");
        Check("shared-marker", paired.TargetXRaw - paired.InitialXRaw == LearningEnvironment.MarkerDelta
            && paired.RemainingXRaw == LearningEnvironment.MarkerDelta, "Both instructions expose initial X plus one eighth of a unit.");
        Check("training-placement", first.XRaw > 0 && first.XRaw <= LearningEnvironment.Scale / 128
            && first.ZRaw > 0 && first.ZRaw <= LearningEnvironment.Scale / 256,
            "Training seeds place the actor in a small positive X/Z region.");
        var unknown = environment.Reset(1000, LearningEnvironment.RightInstruction);
        Check("unseen-placement", unknown.XRaw < 0 && unknown.XRaw >= -LearningEnvironment.Scale / 128
            && unknown.ZRaw < 0 && unknown.ZRaw >= -LearningEnvironment.Scale / 256,
            "Seeds at or above 1000 use a disjoint small negative X/Z region.");

        var actionStart = environment.Reset(17, LearningEnvironment.RightInstruction);
        var right = environment.Step(1);
        Check("right-action-exact", right.XRaw - actionStart.XRaw == LearningEnvironment.RightDelta
            && right.ZRaw == actionStart.ZRaw && right.EpisodeStep == 1, "RIGHT records one bounded positive X displacement.");
        var wait = environment.Step(0);
        Check("fixed-floor-wait", wait.XRaw == right.XRaw && wait.ZRaw == right.ZRaw && wait.Grounded,
            "WAIT and explicitly fixed floor preserve horizontal position without platform carry.");

        var saved = environment.SaveGame();
        var observed = environment.Observation;
        Check("invalid-action-retains-state", Rejected(() => environment.Step(2), "INVALID_ACTION")
            && observed == environment.Observation && saved.AsSpan().SequenceEqual(environment.SaveGame()), "Rejected actions preserve the complete tape, physics, and task observation.");
        Check("invalid-reset-retains-state", Rejected(() => environment.Reset(17, "飛べ"), "INVALID_INSTRUCTION")
            && Rejected(() => environment.Reset(-1, LearningEnvironment.WaitInstruction), "INVALID_SEED")
            && Rejected(() => environment.Reset(17, LearningEnvironment.WaitInstruction, 33), "INVALID_HORIZON")
            && observed == environment.Observation && saved.AsSpan().SequenceEqual(environment.SaveGame()), "Unsupported instruction, seed, and horizon are rejected before episode exchange.");

        var protocol = new LearningProtocol(environment);
        var invalidJson = protocol.Dispatch("{");
        var unknownField = protocol.Dispatch("{\"op\":\"step\",\"action\":0,\"split\":\"test\"}");
        var duplicate = protocol.Dispatch("{\"op\":\"step\",\"action\":0,\"action\":1}");
        Check("strict-protocol-retains-state", !invalidJson.Ok && !unknownField.Ok && !duplicate.Ok
            && observed == environment.Observation && saved.AsSpan().SequenceEqual(environment.SaveGame()), "Malformed JSON, unknown fields, and duplicate keys cannot mutate an episode.");

        var teacherRight = Complete(17, LearningEnvironment.RightInstruction, true);
        var rightFinal = teacherRight.Observation!;
        Check("teacher-right-succeeds", teacherRight.Success && rightFinal.RemainingXRaw == 0
            && rightFinal.EpisodeStep == 16, "Eight RIGHT then WAIT reaches the common marker at the finite horizon.");
        var teacherWait = Complete(17, LearningEnvironment.WaitInstruction, true);
        var waitFinal = teacherWait.Observation!;
        Check("teacher-wait-succeeds", teacherWait.Success && waitFinal.XRaw == waitFinal.InitialXRaw,
            "WAIT succeeds by preserving initial X; it does not navigate to the marker.");
        Check("wrong-right-instruction-fails", !Complete(17, LearningEnvironment.RightInstruction, false).Success,
            "All WAIT actions fail the RIGHT task.");
        Check("wrong-wait-instruction-fails", !Complete(17, LearningEnvironment.WaitInstruction, false).Success,
            "All RIGHT actions fail the WAIT task.");
        var completedSave = teacherRight.SaveGame();
        var completedObservation = teacherRight.Observation;
        Check("done-rejects-additional-step", Rejected(() => teacherRight.Step(0), "EPISODE_DONE")
            && completedObservation == teacherRight.Observation && completedSave.AsSpan().SequenceEqual(teacherRight.SaveGame()),
            "A completed episode cannot continue past its horizon.");
        var bounded = new LearningEnvironment();
        bounded.Reset(1000, LearningEnvironment.RightInstruction, 1);
        bounded.Step(1);
        Check("one-tick-horizon", bounded.Done && !bounded.Success && bounded.Observation!.EpisodeStep == 1,
            "A valid short horizon terminates without claiming an unreachable marker as success.");
        Check("full-save-restore-replay", teacherRight.VerifySavedReplay(),
            "A complete short episode restores PHYWALK1 and replays every recorded physics action to identical bytes.");

        var goalFour = Complete(17, LearningEnvironment.RightInstruction, true, goalSteps: 4);
        var fourFinal = goalFour.Observation!;
        Check("goal-four-teacher-succeeds", goalFour.Success && fourFinal.RemainingXRaw == 0
            && fourFinal.TargetXRaw - fourFinal.InitialXRaw == 4 * LearningEnvironment.RightDelta,
            "Four RIGHT then WAIT reaches the shorter marker using the unchanged observation and success contract.");
        var goalTwelve = Complete(1000, LearningEnvironment.RightInstruction, true, goalSteps: 12);
        var twelveFinal = goalTwelve.Observation!;
        Check("goal-twelve-teacher-succeeds", goalTwelve.Success && twelveFinal.RemainingXRaw == 0
            && twelveFinal.TargetXRaw - twelveFinal.InitialXRaw == 12 * LearningEnvironment.RightDelta,
            "Twelve RIGHT then WAIT reaches the longer marker from the negative seed placement.");

        var distance = new LearningEnvironment();
        var rightTen = distance.Reset(17, LearningEnvironment.RightInstruction, goalSteps: 10);
        var rightTenSave = distance.SaveGame();
        var waitTen = distance.Reset(17, LearningEnvironment.WaitInstruction, goalSteps: 10);
        Check("goal-ten-paired-observations", rightTen == (waitTen with { Instruction = rightTen.Instruction })
            && waitTen.RemainingXRaw == 10 * LearningEnvironment.RightDelta
            && rightTenSave.AsSpan().SequenceEqual(distance.SaveGame()),
            "Both instructions share the same ten-action marker and identical underlying reset physics.");

        var distanceProtocol = new LearningProtocol(distance);
        var distanceBefore = distance.Observation;
        var distanceSave = distance.SaveGame();
        bool goalsRejected = Rejected(() => distance.Reset(17, LearningEnvironment.RightInstruction, goalSteps: 0), "INVALID_GOAL_STEPS")
            && Rejected(() => distance.Reset(17, LearningEnvironment.RightInstruction, goalSteps: 17), "INVALID_GOAL_STEPS");
        foreach (string goal in new[] { "0", "17", "\"8\"", "1.5", "true" })
        {
            var reply = distanceProtocol.Dispatch("{\"op\":\"reset\",\"seed\":17,\"instruction\":\"右へ進め\",\"goalSteps\":" + goal + "}");
            goalsRejected &= !reply.Ok && reply.Error?.Code == (goal is "0" or "17" ? "INVALID_GOAL_STEPS" : "REQUEST_FIELD");
        }
        Check("invalid-goal-retains-state", goalsRejected && distanceBefore == distance.Observation
            && distanceSave.AsSpan().SequenceEqual(distance.SaveGame()),
            "Out-of-range and string, fractional, or boolean goalSteps cannot exchange an accepted episode.");

        var compatible = new LearningEnvironment();
        var compatibleProtocol = new LearningProtocol(compatible);
        var defaultReset = compatibleProtocol.Dispatch("{\"op\":\"reset\",\"seed\":17,\"instruction\":\"右へ進め\"}");
        var defaultSave = compatible.SaveGame();
        var explicitReset = compatibleProtocol.Dispatch("{\"op\":\"reset\",\"seed\":17,\"instruction\":\"右へ進め\",\"goalSteps\":8}");
        Check("default-goal-v1-compatible", defaultReset.Ok && explicitReset.Ok
            && defaultReset.Observation == explicitReset.Observation
            && defaultSave.AsSpan().SequenceEqual(compatible.SaveGame()),
            "Omitting goalSteps retains the v1 eight-action marker and complete default physics bytes.");
        var tooShort = Complete(17, LearningEnvironment.RightInstruction, true, goalSteps: 12, horizon: 4);
        var tooShortFinal = tooShort.Observation!;
        Check("goal-exceeds-horizon", tooShort.Done && !tooShort.Success && tooShortFinal.EpisodeStep == 4
            && tooShortFinal.RemainingXRaw == 8 * LearningEnvironment.RightDelta,
            "A twelve-action marker with a four-step horizon terminates without a false success.");
        Check("goal-twelve-full-save-restore-replay", goalTwelve.VerifySavedReplay(),
            "The longer short episode preserves complete PHYWALK1 validation and identical replay bytes.");
        File.WriteAllBytes(Path.Combine(output, "episode.phywalk"), completedSave);
        File.WriteAllText(Path.Combine(output, "episode.sha256"), Convert.ToHexStringLower(SHA256.HashData(completedSave)) + "\n");
    }
}
