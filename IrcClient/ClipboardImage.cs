using System.Diagnostics;
using SkiaSharp;
using Windows.ApplicationModel.DataTransfer;

namespace IrcClient;

/// <summary>Holt Bilder aus der Zwischenablage oder aus Dateien.</summary>
internal static class ClipboardImage
{
    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    /// <summary>Unter Linux heißen Bilder in der Zwischenablage nach ihrem Dateityp, unter Windows Bitmap.</summary>
    private static readonly string[] Types = ["image/png", "image/jpeg", "image/webp", "image/gif", "image/bmp"];

    /// <summary>Ob ein Bild bereitliegt. Text hat Vorrang, manche Programme legen beides ab.</summary>
    public static bool IsAvailable()
    {
        try
        {
            var content = Clipboard.GetContent();
            return !content.Contains(StandardDataFormats.Text) && (content.Contains(StandardDataFormats.Bitmap) || Types.Any(content.Contains));
        }
        catch (Exception) { return false; } // Die Zwischenablage gehört gerade einem anderen Programm.
    }

    /// <exception cref="IOException">Das Bild lässt sich nicht lesen.</exception>
    public static async Task<byte[]> ReadAsync()
    {
        try
        {
            var content = Clipboard.GetContent();
            byte[] data;
            if (Types.FirstOrDefault(content.Contains) is { } type)
            {
                // Uno liefert unter X11 nichts, wenn das Bild wegen seiner Größe in Stücken kommt, und lässt den Absender dann hängen.
                // Deshalb dürfen zuerst die Programme ran.
                data = OperatingSystem.IsLinux() ? await ReadWithToolAsync(type) : [];
                if (data.Length == 0) data = await content.GetDataAsync(type) as byte[] ?? [];
            }
            else
            {
                using var source = await (await content.GetBitmapAsync()).OpenReadAsync();
                data = await ReadAsync(source.AsStreamForRead());
            }
            if (data.Length == 0) throw new InvalidDataException(T("Die Zwischenablage liefert dieses Bild nicht. Speichere es als Datei und wähle sie mit dem Bildsymbol aus."));
            // Unter Windows liegen dort meist unkomprimierte Bilder.
            return data is [(byte)'B', (byte)'M', ..] ? await Task.Run(() => ToPng(data)) : data;
        }
        catch (Exception ex) when (ex is not (IOException or InvalidDataException)) { throw new IOException(T("Die Zwischenablage lässt sich nicht lesen."), ex); }
    }

    /// <summary>Fragt die üblichen Programme dafür, falls eines installiert ist.</summary>
    /// <returns>Leer, wenn keines etwas liefert.</returns>
    private static async Task<byte[]> ReadWithToolAsync(string type)
    {
        foreach (var (program, arguments) in new[] { ("wl-paste", new[] { "--type", type }), ("xclip", new[] { "-selection", "clipboard", "-target", type, "-out" }) })
        {
            if (program == "wl-paste" && Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is null) continue;
            var start = new ProcessStartInfo(program, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };
            try
            {
                using var process = Process.Start(start);
                if (process is null) continue;
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try
                {
                    var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, limit.Token);
                    var data = await ReadAsync(process.StandardOutput.BaseStream, limit.Token);
                    await errors;
                    await process.WaitForExitAsync(limit.Token);
                    if (process.ExitCode == 0 && data.Length > 0) return data;
                }
                finally
                {
                    if (!process.HasExited) process.Kill();
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or OperationCanceledException) { } // Nicht installiert oder hängt.
        }
        return [];
    }

    /// <exception cref="IOException">Die Datei lässt sich nicht lesen.</exception>
    public static async Task<byte[]> ReadFileAsync(string path)
    {
        if (!Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException(T("Möglich sind PNG, JPEG, GIF und WebP."));
        await using var file = File.OpenRead(path);
        return await ReadAsync(file);
    }

    private static async Task<byte[]> ReadAsync(Stream source, CancellationToken ct = default)
    {
        // Unkomprimierte Bilder sind viel größer als das, was später hochgeladen wird.
        const long Limit = 4L * CleanImage.MaxBytes;
        using var result = new MemoryStream();
        var buffer = new byte[81920];
        for (int count; (count = await source.ReadAsync(buffer, ct)) > 0;)
        {
            if (result.Length + count > Limit) throw new InvalidDataException(T("Das Bild ist zu groß."));
            result.Write(buffer, 0, count);
        }
        return result.ToArray();
    }

    private static byte[] ToPng(byte[] data)
    {
        using var bitmap = SKBitmap.Decode(data) ?? throw new InvalidDataException(T("Das Bild in der Zwischenablage ist beschädigt."));
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
