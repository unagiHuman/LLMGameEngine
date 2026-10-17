using Engine.Contracts;
using Engine.Simulation;
using Engine.Simulation.Authoring;

internal static class LogicHostChecks
{
    internal static int Run()
    {
        int assertions = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("FAILED host bridge: " + name);
            assertions++;
        }
        void Reject<T>(Action action, string name) where T : Exception
        {
            try { action(); }
            catch (T) { assertions++; return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name + ": " + name);
        }
        void Code(Action action, string expected)
        {
            try { action(); }
            catch (LogicAuthoringException error) { Check(error.Code == expected, expected); return; }
            throw new InvalidOperationException("Expected " + expected);
        }

        var control = new LogicState("host.control");
        var drive = control.Int64("drive", minimum: -10, maximum: 10);
        var boost = control.Boolean("boost");
        var title = control.Text("title", "player", maximumLength: 16);
        var link = control.Reference("link");
        var position = new LogicState("host.position");
        var x = position.Int64("x", unit: "raw-position");
        var recipe = new LogicRecipe(control, position).Use("move", new LogicRule(
            new("host.move", 1, reads: [control, position], writes: [position]), frame =>
            {
                foreach (var actor in frame.Query(control, position))
                    actor.Write(x, checked(actor.Read(x) + actor.Read(drive) * (actor.Read(boost) ? 2 : 1)));
            }));
        var world = recipe.Build(seed: 42);
        var player = world.Spawn("player", "Player", control.Create(), position.Create());
        var emptyActor = world.Spawn("empty", "Empty");
        var beforeCapture = world.Capture();
        byte[] before = world.Save();
        var emptyInput = world.CreateInput();
        var oneField = emptyInput.With(player, drive, 3);
        var input = oneField.With(player, boost, true).With(player, title, "ready")
            .With<EntityId?>(player, link, emptyActor.Id);
        Check(emptyInput.Count == 0 && oneField.Count == 1 && input.Count == 4, "input is immutable");
        Check(input.Tick == 1 && world.Tick == 0 && world.Save().SequenceEqual(before), "building input is not a mutation");
        Code(() => input.With(player, drive, 2), "LOGIC_INPUT_DUPLICATE");
        Reject<EcsException>(() => emptyInput.With(player, drive, 11), "typed input range");
        Reject<EcsException>(() => emptyInput.With(emptyActor, drive, 1), "input requires existing state");
        Check(world.Save().SequenceEqual(before), "invalid input construction leaves world unchanged");

        // Input for one field must not replace another field edited since the batch was made.
        var onlyDrive = emptyInput.With(player, drive, 1);
        player.Write(title, "host-edit");
        world.Step(onlyDrive);
        Check(player.Read(x) == 1 && player.Read(title) == "host-edit", "same-Tick unrelated edits survive input merge");
        Code(() => world.Step(input), "LOGIC_INPUT_TICK");
        Code(() => onlyDrive.With(player, boost, false), "LOGIC_INPUT_TICK");
        var secondInput = world.CreateInput().With(player, drive, 3).With(player, boost, true)
            .With(player, title, "ready").With<EntityId?>(player, link, emptyActor.Id);
        world.Step(secondInput);
        Check(player.Read(x) == 7 && player.Read(drive) == 3 && player.Read(boost), "all input fields visible in the same Tick");
        Check(player.Read(title) == "ready" && player.Read(link) == emptyActor.Id, "text and reference input");
        Code(() => world.Step(secondInput), "LOGIC_INPUT_TICK");
        Check(world.Tick == 2 && player.Read(x) == 7, "committed input cannot run twice");

        // Parameterless Step remains available, and an empty input produces identical ECS bytes.
        var legacy = recipe.Build(seed: 5);
        var explicitEmpty = recipe.Build(seed: 5);
        legacy.Spawn("player", "Player", control.Create(drive.Value(2)), position.Create());
        explicitEmpty.Spawn("player", "Player", control.Create(drive.Value(2)), position.Create());
        legacy.Step(); explicitEmpty.Step(explicitEmpty.CreateInput());
        Check(legacy.Save().SequenceEqual(explicitEmpty.Save()), "empty batch preserves legacy Step semantics");
        var foreignInput = legacy.CreateInput();
        Code(() => world.Step(foreignInput), "LOGIC_INPUT_OWNER");
        Code(() => world.CreateInput().With(legacy.Resolve("player"), drive, 1), "LOGIC_ACTOR_OWNER");
        var foreignControl = new LogicState("host.control");
        var foreignDrive = foreignControl.Int64("drive");
        Code(() => world.CreateInput().With(player, foreignDrive, 1), "LOGIC_STATE_OWNER");

        // A failed Tick preserves input, earlier writes, RNG, Tick, and live actor handles.
        bool injectFailure = true; // Test-only fault switch, not game continuation state.
        LogicActorView? failedView = null;
        var failureRecipe = new LogicRecipe(control, position)
            .Use("move", LogicRules.AddPerTick(x, drive))
            .Use("fault", new LogicRule(new("host.fault", 1, reads: [control], writes: [position], usesRandom: true), frame =>
            {
                failedView = frame.Query(control, position)[0];
                _ = frame.NextRandomUInt32();
                failedView.Write(x, checked(failedView.Read(x) + 1));
                if (injectFailure) throw new InvalidOperationException("injected");
            }), after: ["move"]);
        var retry = failureRecipe.Build(seed: 9);
        var retryActor = retry.Spawn("player", "Player", control.Create(), position.Create());
        var retryInput = retry.CreateInput().With(retryActor, drive, 4);
        byte[] retryBefore = retry.Save();
        try { retry.Step(retryInput); throw new InvalidOperationException("expected injected failure"); }
        catch (LogicExecutionException error) { Check(error.Slot == "fault", "slot attribution is retained"); }
        Check(retry.Save().SequenceEqual(retryBefore), "failed input and complete Tick roll back");
        Check(retryActor.Read(drive) == 0 && retryActor.Read(x) == 0 && retry.Tick == 0, "old handles still see accepted data");
        Code(() => failedView!.Read(x), "LOGIC_FRAME_EXPIRED");
        Check(retry.Capture().Get("player").Read(x) == 0, "capture does not publish a failed candidate");
        injectFailure = false;
        retry.Step(retryInput);
        Check(retryActor.Read(x) == 5 && retryActor.Read(drive) == 4, "same batch can retry after failure");
        var once = failureRecipe.Build(seed: 9);
        var onceActor = once.Spawn("player", "Player", control.Create(), position.Create());
        once.Step(once.CreateInput().With(onceActor, drive, 4));
        Check(retry.Save().SequenceEqual(once.Save()), "retry has identical state and RNG to one successful Tick");

        // A stale generation in a later assignment must prevent every earlier assignment from publishing.
        var doomed = world.Spawn("doomed", "Doomed", control.Create(), position.Create());
        var staleGeneration = world.CreateInput().With(player, drive, 9).With(doomed, drive, 1);
        world.Destroy(doomed);
        var recreated = world.Spawn("doomed", "Recreated", control.Create(), position.Create());
        byte[] beforeStale = world.Save();
        Reject<EcsException>(() => world.Step(staleGeneration), "stale generation input");
        Check(world.Save().SequenceEqual(beforeStale) && recreated.Read(drive) == 0, "invalid batch has no partial writes");

        // References are validated by the existing ECS candidate, not silently accepted by the wrapper.
        var dangling = world.CreateInput().With(player, drive, 8).With<EntityId?>(player, link,
            EntityId.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"));
        byte[] beforeDangling = world.Save();
        Reject<EcsException>(() => world.Step(dangling), "dangling reference input");
        Check(world.Save().SequenceEqual(beforeDangling), "candidate validation fails atomically");

        var snapshot = world.Capture();
        Check(snapshot.Tick == 2 && snapshot.Count == 3, "capture identifies its accepted Tick");
        Check(snapshot.Get("player").Read(x) == 7 && snapshot.Get(player.Id).Read(title) == "ready", "typed capture reads");
        Check(snapshot.Query(control, position).Length == 2 && snapshot.Query().Length == 3, "captured logical query");
        Check(!snapshot.Get("empty").Has(control), "absent state is observable");
        Code(() => snapshot.Get("empty").Read(drive), "LOGIC_STATE_MISSING");
        Code(() => snapshot.Query(control, control), "LOGIC_QUERY_DUPLICATE");
        Code(() => snapshot.Query(foreignControl), "LOGIC_STATE_OWNER");
        Code(() => snapshot.Get("player").Read(foreignDrive), "LOGIC_STATE_OWNER");
        Code(() => snapshot.Get("missing"), "LOGIC_ACTOR_UNKNOWN");
        var returnedActors = snapshot.Actors;
        Array.Clear(returnedActors);
        var returnedQuery = snapshot.Query(control);
        Array.Clear(returnedQuery);
        Check(snapshot.Get("player").Read(x) == 7 && snapshot.Query(control).Length == 2, "returned arrays do not alias snapshot storage");
        Check(snapshot.Actors.Select(actor => actor.Id).SequenceEqual(snapshot.Actors.Select(actor => actor.Id).Order()), "stable capture order");
        player.Write(x, 100);
        world.Step();
        Check(beforeCapture.Get("player").Read(x) == 0 && snapshot.Get("player").Read(x) == 7, "captures survive subsequent edits and Ticks");
        Check(Task.Run(() => snapshot.Get("player").Read(x)).GetAwaiter().GetResult() == 7, "snapshot can be read on another thread");
        Code(() => Task.Run(() => world.CreateInput()).GetAwaiter().GetResult(), "LOGIC_THREAD");

        var beforeRestore = world.CreateInput().With(player, drive, -1);
        byte[] saved = world.Save();
        byte[] corrupt = (byte[])saved.Clone(); corrupt[^1] ^= 1;
        Reject<EcsException>(() => world.Restore(corrupt), "invalid restore");
        world.Step(beforeRestore);
        Check(player.Read(drive) == -1, "failed restore leaves an input batch usable");
        var staleEpoch = world.CreateInput().With(player, drive, 0);
        world.Restore(world.Save()); // Same Tick, but a different world lifetime.
        Code(() => world.Step(staleEpoch), "LOGIC_INPUT_EXPIRED");
        Code(() => staleEpoch.With(player, drive, 1), "LOGIC_INPUT_EXPIRED");
        player = world.Resolve("player");
        world.Step(world.CreateInput().With(player, drive, 0));
        Check(player.Read(drive) == 0 && snapshot.Get("player").Read(x) == 7, "new input after restore; historical capture unaffected");
        world.Destroy(player);
        Check(snapshot.Get("player").Read(x) == 7, "capture survives actor deletion");

        LogicWorld? guarded = null;
        var guardRecipe = new LogicRecipe(control).Use("guard", new LogicRule(new("host.guard", 1), frame =>
        {
            guarded!.Capture();
        }));
        guarded = guardRecipe.Build();
        byte[] guardedBefore = guarded.Save();
        try { guarded.Step(guarded.CreateInput()); throw new InvalidOperationException("expected reentrancy rejection"); }
        catch (LogicExecutionException error) { Check(error.Code == "LOGIC_REENTRANT", "capture cannot observe an in-flight candidate"); }
        Check(guarded.Save().SequenceEqual(guardedBefore), "reentrancy rejection leaves state unchanged");
        return assertions;
    }
}
