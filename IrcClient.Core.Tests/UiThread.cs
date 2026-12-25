using System.Collections.Concurrent;

namespace IrcClient.Core.Tests;

/// <summary>Hilfen für Tests, die wie der Client in einem einzigen Thread laufen müssen.</summary>
internal static class UiThread
{
    public static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    /// <summary>Bildet den UI-Thread nach, auf dem die Sitzung im Client läuft.</summary>
    public static void Run(Func<Task> action)
    {
        var queue = new Pump();
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(queue);
        try
        {
            var task = action();
            task.ContinueWith(_ => queue.Work.CompleteAdding(), TaskScheduler.Default);
            foreach (var (callback, state) in queue.Work.GetConsumingEnumerable()) callback(state);
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class Pump : SynchronizationContext
    {
        public BlockingCollection<(SendOrPostCallback, object?)> Work { get; } = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            try { Work.Add((d, state)); }
            catch (InvalidOperationException) { } // Der Test ist schon vorbei.
        }
    }
}
