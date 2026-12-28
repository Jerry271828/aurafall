using System.Collections.Concurrent;

namespace Jarvis.Tests;

/// Runs a test on one thread that also takes what is posted to it, as the bar does in the app.
public sealed class OneThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback, object?)> work = [];
    public override void Post(SendOrPostCallback d, object? state) { try { work.Add((d, state)); } catch (InvalidOperationException) { } }

    public static void Run(Func<Task> test, int seconds = 30)
    {
        Exception? problem = null;
        var runner = new Thread(() =>
        {
            var context = new OneThread();
            SetSynchronizationContext(context);
            try
            {
                var task = test();
                task.ContinueWith(_ => context.work.CompleteAdding(), TaskScheduler.Default);
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
                foreach (var (d, state) in context.work.GetConsumingEnumerable(limit.Token)) d(state);
                task.GetAwaiter().GetResult();
            }
            catch (Exception e) { problem = e is OperationCanceledException ? new TimeoutException($"The test took longer than {seconds} s.") : e; }
        });
        runner.Start();
        runner.Join();
        if (problem is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(problem);
    }

    public static async Task Until(Func<bool> isTrue, int seconds = 15, string what = "")
    {
        var end = Environment.TickCount64 + seconds * 1000;
        while (!isTrue())
        {
            if (Environment.TickCount64 > end) throw new TimeoutException("This never happened: " + what);
            await Task.Delay(10);
        }
    }
}
