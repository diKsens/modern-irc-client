namespace IrcClient.WindowsTest;

internal static class Wait
{
    /// <summary>Fragt so lange nach, bis die Bedingung gilt. Feste Pausen wären auf langsamen Build-Rechnern unzuverlässig.</summary>
    public static void Until(string what, Func<bool> condition, int seconds = 20)
    {
        var limit = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition())
        {
            if (DateTime.UtcNow > limit) throw new TimeoutException($"Nicht erreicht: {what}");
            Thread.Sleep(100);
        }
    }
}
