using System.Diagnostics;
using System.Text.Json;

namespace Engine.Rendering.PipelineProbe;

internal static class LiveCompletionWaitChecks
{
    private static readonly TimeSpan FixtureTimeout = TimeSpan.FromSeconds(10);

    internal static int Run(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (Directory.Exists(directory) || File.Exists(directory)) return 2;
        Directory.CreateDirectory(directory);
        var report = new LiveCompletionWaitCheckReport();
        try
        {
            PriorityAndFastPath(report);
            PumpAndFifo(report);
            ExceptionsAndAffinity(report);
            BlockedOutcome(report, pair: false, cancel: false);
            BlockedOutcome(report, pair: true, cancel: false);
            BlockedOutcome(report, pair: true, cancel: true);
            AbsoluteTimeout(report);
            Legacy(report);
            report.Status = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); }
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, LiveJson.Default.LiveCompletionWaitCheckReport));
        Console.WriteLine($"Live completion wait: {report.Status}, {report.Checks.Count} checks");
        return report.Status == "passed" ? 0 : 1;
    }

    private static TaskCompletionSource<T> Completion<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static void Check(LiveCompletionWaitCheckReport report, bool condition, string name, string detail)
    {
        report.Checks.Add(new(name, condition, detail));
        if (!condition) throw new InvalidOperationException("VERIFY_COMPLETION_WAIT_" + name);
    }
    private static void Await(ManualResetEventSlim signal, string name)
    { if (!signal.Wait(FixtureTimeout)) throw new TimeoutException("VERIFY_COMPLETION_SIGNAL_" + name); }
    private static void Join(Thread thread)
    { if (!thread.Join(FixtureTimeout)) throw new TimeoutException("VERIFY_COMPLETION_JOIN"); }
    private static void WaitUntilBlocked(Thread owner)
    {
        // Fixture-only synchronization establishes an actual blocking wait. No
        // polling cadence, synthetic wake or test hook is added to the Live helper.
        if (!SpinWait.SpinUntil(() => (owner.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0,
                FixtureTimeout)) throw new TimeoutException("VERIFY_COMPLETION_NOT_BLOCKED");
    }

    private static void PriorityAndFastPath(LiveCompletionWaitCheckReport report)
    {
        var wait = new LiveCompletionWait(); long deadline = LiveCompletionWait.Deadline(FixtureTimeout);
        Task<int> required = Task.FromResult(7), render = Task.FromResult(8);
        Check(report, wait.Mode == "pump-render-while-reply-wait"
            && wait.WaitForEither(required, render, deadline) == LiveCompletionReady.RequiredReady,
            "both-ready-required-priority", "A ready reply is consumed before a ready render; the helper never fabricates release or reorders the caller's queue.");
        Check(report, wait.WaitResult(required, deadline) == 7 && wait.Inspect().RetainedTasks == 0,
            "ready-result-and-clear", "The original Task value is returned and the helper holds no Task reference after the call.");
        for (int i = 0; i < 128; i++) _ = wait.WaitForEither(required, render, deadline);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++) _ = wait.WaitForEither(required, render, deadline);
        report.ReadyPathAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(report, report.ReadyPathAllocatedBytes == 0 && wait.Inspect().BlockingWaits == 0,
            "warmed-ready-fast-path", "1024 already-completed calls add no managed allocation on the fixture thread; this does not assert zero allocation for a blocking BCL wait.");
        report.Observations.Add(wait.Inspect());
    }

    private static void PumpAndFifo(LiveCompletionWaitCheckReport report)
    {
        var required = Completion<int>(); var head = Completion<int>(); var tail = Completion<int>();
        // The later render is completed first; only the FIFO head is offered to
        // the waiter, exactly as the production PendingDraws queue does.
        tail.SetResult(2);
        using var started = new ManualResetEventSlim(); using var pumped = new ManualResetEventSlim();
        Exception? failure = null; LiveCompletionWaitObservation? observation = null;
        var order = new List<int>(2); LiveCompletionReady first = default, second = default, final = default;
        bool replyStillPending = false; int producerThread = 0, continuationThread = 0;
        Task continuation = head.Task.ContinueWith(_ => continuationThread = Environment.CurrentManagedThreadId,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        var owner = new Thread(() =>
        {
            try
            {
                var wait = new LiveCompletionWait(); long deadline = LiveCompletionWait.Deadline(FixtureTimeout);
                var queue = new Queue<Task<int>>(2); queue.Enqueue(head.Task); queue.Enqueue(tail.Task);
                started.Set(); first = wait.WaitForEither(required.Task, queue.Peek(), deadline);
                order.Add(wait.WaitResult(queue.Dequeue(), deadline)); replyStillPending = !required.Task.IsCompleted;
                second = wait.WaitForEither(required.Task, queue.Peek(), deadline);
                order.Add(wait.WaitResult(queue.Dequeue(), deadline)); pumped.Set();
                final = wait.WaitForEither(required.Task, null, deadline);
                _ = wait.WaitResult(required.Task, deadline); observation = wait.Inspect();
            }
            catch (Exception error) { failure = error; pumped.Set(); }
        }) { IsBackground = true, Name = "Live-completion-fixture-owner" };
        owner.Start();
        try
        {
            Await(started, "fifo-start"); WaitUntilBlocked(owner);
            Check(report, !pumped.IsSet && !required.Task.IsCompleted,
                "completed-tail-does-not-bypass-head", "The owner remains in a real wait while only the second render is completed; the queue remains bounded to two.");
            var producer = new Thread(() => { producerThread = Environment.CurrentManagedThreadId; head.SetResult(1); })
                { IsBackground = true, Name = "Live-completion-fixture-producer" };
            producer.Start(); Join(producer); Await(pumped, "fifo-pump");
            if (failure is not null) throw new InvalidOperationException("VERIFY_COMPLETION_OWNER", failure);
            Check(report, first == LiveCompletionReady.RenderReady && second == LiveCompletionReady.RenderReady
                && order.SequenceEqual([1, 2]) && replyStillPending && !required.Task.IsCompleted,
                "actual-render-wake-and-fifo-pump", "Actual Task completion wakes the blocked owner and both accepted FIFO renders are adopted while the older reply is still unfinished; no extra render is submitted.");
            required.SetResult(3); Join(owner);
            if (failure is not null) throw new InvalidOperationException("VERIFY_COMPLETION_OWNER", failure);
            continuation.WaitAsync(FixtureTimeout).GetAwaiter().GetResult();
            Check(report, final == LiveCompletionReady.RequiredReady && observation is { RetainedTasks: 0, RenderReady: 2 }
                && observation.BlockingWaits >= 1, "reply-later-ready-and-clear",
                "The same absolute reply budget continues after pumps, then releases all helper references when the actual reply completes.");
            Check(report, producerThread != 0 && continuationThread != 0 && producerThread != continuationThread,
                "public-continuation-remains-noninline", "An ExecuteSynchronously user continuation on a RunContinuationsAsynchronously fixture Task does not run on the producer thread. This is a CPU waiter check, not a new GPU settlement proof.");
            report.Observations.Add(observation!);
        }
        finally
        {
            head.TrySetResult(1); required.TrySetResult(3); Join(owner);
            continuation.WaitAsync(FixtureTimeout).GetAwaiter().GetResult();
        }
    }

    private static void ExceptionsAndAffinity(LiveCompletionWaitCheckReport report)
    {
        var wait = new LiveCompletionWait(); long deadline = LiveCompletionWait.Deadline(FixtureTimeout);
        var original = new CompletionWaitFixtureException(); var failed = Completion<int>(); failed.SetException(original);
        Check(report, wait.WaitForEither(failed.Task, null, deadline) == LiveCompletionReady.RequiredReady,
            "fault-is-ready", "A fault is ready for exact outcome retrieval, rather than being mistaken for a timeout or a dropped render.");
        Exception? observed = null;
        try { _ = wait.WaitResult(failed.Task, deadline); } catch (Exception error) { observed = error; }
        Check(report, ReferenceEquals(original, observed), "fault-original-type-and-instance",
            "GetAwaiter retrieval preserves the original exception instance instead of exposing Task.Wait's AggregateException.");
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        var cancelled = Completion<int>(); cancelled.SetCanceled(cancellation.Token);
        CancellationToken token = default;
        try { _ = wait.WaitResult(cancelled.Task, deadline); } catch (OperationCanceledException error) { token = error.CancellationToken; }
        Check(report, token == cancellation.Token && wait.Inspect().RetainedTasks == 0,
            "cancel-token-and-failure-clear", "Cancellation keeps its original token and outcome retrieval leaves no private Task reference.");
        var pending = Completion<int>();
        Check(report, wait.WaitForEither(pending.Task, failed.Task, deadline) == LiveCompletionReady.RenderReady,
            "render-fault-is-ready", "A faulted FIFO render is surfaced for normal failure handling; this helper does not publish a success or mutate old state.");
        Exception? wrongThread = null;
        var worker = new Thread(() =>
        {
            try { _ = wait.WaitForEither(Task.CompletedTask, null, deadline); }
            catch (Exception error) { wrongThread = error; }
        }) { IsBackground = true };
        worker.Start(); Join(worker);
        Check(report, wrongThread is InvalidOperationException { Message: "LIVE_COMPLETION_WAIT_MAIN_AFFINITY" }
            && wait.Inspect().RetainedTasks == 0, "main-affinity-rejected",
            "A worker cannot mutate the Main-owned waiter or retain new tasks through a rejected call.");
        report.Observations.Add(wait.Inspect());
    }

    private static void BlockedOutcome(LiveCompletionWaitCheckReport report, bool pair, bool cancel)
    {
        var required = Completion<int>(); var render = Completion<int>();
        var original = new CompletionWaitFixtureException();
        using var cancellation = new CancellationTokenSource(); using var started = new ManualResetEventSlim();
        Exception? outcome = null; LiveCompletionWaitObservation? observation = null;
        var owner = new Thread(() =>
        {
            var wait = new LiveCompletionWait();
            try
            {
                long deadline = LiveCompletionWait.Deadline(FixtureTimeout); started.Set();
                _ = wait.WaitForEither(required.Task, pair ? render.Task : null, deadline);
                _ = wait.WaitResult(required.Task, deadline);
            }
            catch (Exception error) { outcome = error; }
            finally { observation = wait.Inspect(); }
        }) { IsBackground = true };
        owner.Start();
        try
        {
            Await(started, "failure-start"); WaitUntilBlocked(owner);
            if (cancel) { cancellation.Cancel(); required.SetCanceled(cancellation.Token); }
            else required.SetException(original);
            Join(owner);
            Check(report, cancel ? outcome is OperationCanceledException cancelled && cancelled.CancellationToken == cancellation.Token
                    : ReferenceEquals(outcome, original),
                cancel ? "blocked-pair-cancellation-original-token" : pair ? "blocked-pair-fault-original-instance" : "blocked-single-fault-original-instance",
                "An actual completion wakes a synchronous BCL wait; outcome retrieval preserves the producer's exception or token rather than AggregateException.");
            Check(report, observation is { RetainedTasks: 0 } && observation.BlockingWaits == 1 && !render.Task.IsCompleted,
                cancel ? "blocked-cancel-clear-no-other-settlement" : pair ? "blocked-pair-fault-clear" : "blocked-single-fault-clear",
                "The failure path clears private scratch references and does not settle the other Task or fabricate a completed render.");
            report.Observations.Add(observation!);
        }
        finally { required.TrySetResult(0); render.TrySetResult(0); Join(owner); }
    }

    private static void AbsoluteTimeout(LiveCompletionWaitCheckReport report)
    {
        var wait = new LiveCompletionWait(); var required = Completion<int>(); var render = Completion<int>();
        long deadline = LiveCompletionWait.Deadline(TimeSpan.FromMilliseconds(35));
        Check(report, wait.WaitForEither(required.Task, Task.CompletedTask, deadline) == LiveCompletionReady.RenderReady,
            "pump-keeps-existing-budget", "A render-ready wake does not replace the caller's absolute required-reply deadline.");
        Exception? timedOut = null;
        try { _ = wait.WaitForEither(required.Task, render.Task, deadline); } catch (Exception error) { timedOut = error; }
        Check(report, timedOut is TimeoutException && Stopwatch.GetTimestamp() >= deadline
            && !required.Task.IsCompleted && !render.Task.IsCompleted && wait.Inspect().RetainedTasks == 0,
            "absolute-timeout-no-settlement-clear", "The real blocking wait expires at the original budget without settling either Task, and clears its private pair references.");
        long blocked = wait.Inspect().BlockingWaits;
        try { _ = wait.WaitForEither(required.Task, render.Task, deadline); } catch (TimeoutException) { }
        Check(report, wait.Inspect().BlockingWaits == blocked && wait.Inspect().Timeouts == 2,
            "expired-budget-not-extended", "Repeating a pump wait with the expired deadline never starts another blocking wait or grants another 30-second budget.");
        try { _ = wait.WaitForEither(required.Task, Task.CompletedTask, deadline); } catch (TimeoutException) { }
        Check(report, wait.Inspect().BlockingWaits == blocked && wait.Inspect().Timeouts == 3,
            "ready-render-cannot-extend-expired-reply", "A ready render also respects an expired required-reply budget while the actual reply remains unfinished.");
        required.SetResult(9); render.SetResult(10);
        Check(report, wait.WaitResult(required.Task, LiveCompletionWait.Deadline(FixtureTimeout)) == 9
            && wait.Inspect().RetainedTasks == 0, "reuse-after-timeout",
            "Late real completion after timeout and the next normal wait remain usable without retaining a stale pair.");
        report.Observations.Add(wait.Inspect());
    }

    private static void Legacy(LiveCompletionWaitCheckReport report)
    {
        var required = Completion<int>(); using var started = new ManualResetEventSlim();
        Exception? failure = null; LiveCompletionReady ready = default; LiveCompletionWaitObservation? observation = null;
        var owner = new Thread(() =>
        {
            try
            {
                var wait = new LiveCompletionWait(legacy: true); started.Set();
                ready = wait.WaitForEither(required.Task, Task.CompletedTask, LiveCompletionWait.Deadline(FixtureTimeout));
                observation = wait.Inspect();
            }
            catch (Exception error) { failure = error; }
        }) { IsBackground = true };
        owner.Start();
        try
        {
            Await(started, "legacy-start"); WaitUntilBlocked(owner);
            Check(report, !required.Task.IsCompleted, "legacy-waits-required-despite-render-ready",
                "The comparison mode uses the former blocking reply path even when a render is already complete.");
            required.SetResult(11); Join(owner);
            if (failure is not null) throw new InvalidOperationException("VERIFY_COMPLETION_LEGACY", failure);
            Check(report, ready == LiveCompletionReady.RequiredReady
                && observation is { Mode: "blocking-reply-wait", RenderReady: 0, RetainedTasks: 0 },
                "legacy-fixed-mode-and-clear", "Policy is fixed at construction, reports the requested mode, and retains no caller Task after waiting.");
            report.Observations.Add(observation!);
        }
        finally { required.TrySetResult(11); Join(owner); }
    }

    private sealed class CompletionWaitFixtureException : Exception { }
}

internal sealed record LiveCompletionWaitCheck(string Name, bool Passed, string Detail);
internal sealed class LiveCompletionWaitCheckReport
{
    public string Status { get; set; } = "failed";
    public string? Failure { get; set; }
    public long ReadyPathAllocatedBytes { get; set; }
    public List<LiveCompletionWaitCheck> Checks { get; set; } = [];
    public List<LiveCompletionWaitObservation> Observations { get; set; } = [];
}
