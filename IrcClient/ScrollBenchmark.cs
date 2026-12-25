using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml.Media;

namespace IrcClient;

/// <summary>Misst Bildabstände beim Scrollen und bei schnell eintreffenden Nachrichten (Start mit --bench).</summary>
internal static class ScrollBenchmark
{
    public static IEnumerable<ChatLine> CreateLines(int count)
    {
        const string filler = "Das ist eine Testnachricht mit etwas mehr Text, damit manche Zeilen umbrechen. ";
        for (var i = 0; i < count; i++)
            yield return new ChatLine(LineKind.Message, $"nutzer{i % 37}",
                $"#{i} \u000304rot\u0003 " + string.Concat(Enumerable.Repeat(filler, i % 5)));
    }

    public static async Task RunAsync(ScrollViewer viewer, ItemsRepeater list, ObservableCollection<ChatLine> lines)
    {
        ReportMemory("leer");
        foreach (var line in CreateLines(50_000)) lines.Add(line);
        await Task.Delay(1000);
        Console.WriteLine($"BENCH ende sichtbar: offset={viewer.VerticalOffset:F0} max={viewer.ScrollableHeight:F0} " +
                          $"container={VisualTreeHelper.GetChildrenCount(list)}");

        await MeasureAsync("scrollen 120px/bild", 300, _ =>
            viewer.ChangeView(null, viewer.VerticalOffset - 120, null, true));
        await MeasureAsync("spruenge", 100, i =>
            viewer.ChangeView(null, viewer.ScrollableHeight * (i * 37 % 100) / 100, null, true));
        viewer.ChangeView(null, viewer.ScrollableHeight, null, true);
        await Task.Delay(500);
        await MeasureAsync("2 neue zeilen/bild", 300, i =>
        {
            foreach (var line in CreateLines(2)) lines.Add(line);
        });

        await Task.Delay(500);
        Console.WriteLine($"BENCH am ende: rest={viewer.ScrollableHeight - viewer.VerticalOffset:F0}px");
        Console.WriteLine($"BENCH container={VisualTreeHelper.GetChildrenCount(list)} zeilen={lines.Count}");
        ReportMemory("voll");
        GC.Collect();
        ReportMemory("voll, aufgeräumt");
    }

    private static void ReportMemory(string name)
    {
        var info = GC.GetGCMemoryInfo();
        Console.WriteLine($"BENCH speicher {name}: prozess={Environment.WorkingSet >> 20}MB belegt={GC.GetTotalMemory(false) >> 20}MB reserviert={info.TotalCommittedBytes >> 20}MB");
    }

    private static async Task MeasureAsync(string name, int frames, Action<int> step)
    {
        var times = new List<double>(frames);
        var done = new TaskCompletionSource();
        var last = Stopwatch.GetTimestamp();

        void OnRendering(object? sender, object e)
        {
            var now = Stopwatch.GetTimestamp();
            times.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
            last = now;
            if (times.Count > frames) done.TrySetResult();
            else step(times.Count);
        }

        CompositionTarget.Rendering += OnRendering;
        await Task.WhenAny(done.Task, Task.Delay(20_000));
        CompositionTarget.Rendering -= OnRendering;

        var sorted = times.Skip(1).Order().ToArray();
        if (sorted.Length == 0) { Console.WriteLine($"BENCH {name}: keine Bilder"); return; }
        Console.WriteLine($"BENCH {name}: bilder={sorted.Length} median={sorted[sorted.Length / 2]:F1}ms " +
                          $"p95={sorted[(int)(sorted.Length * .95)]:F1}ms max={sorted[^1]:F1}ms");
    }
}
