using System.Buffers.Binary;

namespace IrcClient.Core;

/// <summary>
/// Ein Bild ohne Angaben zu Aufnahmeort, Kamera oder Bearbeitung. Die Bilddaten selbst bleiben unverändert, es geht also keine Qualität verloren.
/// Behalten wird nur, was für die richtige Anzeige nötig ist. Alles Unbekannte fällt weg.
/// </summary>
public sealed class CleanImage
{
    public const int MaxBytes = 64 * 1024 * 1024;

    private static readonly string[] PngChunks =
    [
        "IHDR", "PLTE", "IDAT", "IEND", "tRNS", "gAMA", "cHRM", "sRGB", "iCCP", "cICP", "mDCV", "cLLI", "sBIT", "bKGD", "hIST", "pHYs", "acTL", "fcTL", "fdAT",
    ];
    private static readonly string[] WebpChunks = ["VP8 ", "VP8L", "VP8X", "ALPH", "ANIM", "ANMF", "ICCP"];

    private CleanImage(byte[] data, string extension, string mediaType) => (Data, Extension, MediaType) = (data, extension, mediaType);

    public byte[] Data { get; }
    public string Extension { get; }
    public string MediaType { get; }

    /// <exception cref="InvalidDataException">Das ist kein PNG, JPEG, GIF oder WebP, oder die Datei ist beschädigt.</exception>
    public static CleanImage From(byte[] source)
    {
        if (source.Length > MaxBytes) throw new InvalidDataException(T("Das Bild ist größer als {0} MB.", MaxBytes >> 20));
        ReadOnlySpan<byte> d = source;
        try
        {
            if (d.StartsWith(PngStart)) return new(Png(d), ".png", "image/png");
            if (d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return new(Jpeg(d), ".jpg", "image/jpeg");
            if (d.StartsWith("GIF87a"u8) || d.StartsWith("GIF89a"u8)) return new(Gif(d), ".gif", "image/gif");
            if (d.StartsWith("RIFF"u8) && d.Length > 12 && d[8..12].SequenceEqual("WEBP"u8)) return new(Webp(d), ".webp", "image/webp");
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException) { throw new InvalidDataException(T("Die Bilddatei ist beschädigt."), ex); }
        throw new InvalidDataException(T("Teilen lassen sich nur Bilder im Format PNG, JPEG, GIF oder WebP."));
    }

    private static ReadOnlySpan<byte> PngStart => [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];

    private static byte[] Png(ReadOnlySpan<byte> d)
    {
        var result = new MemoryStream(d.Length);
        result.Write(PngStart);
        for (var i = 8; ;)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(d[i..]));
            var chunk = d.Slice(i, checked(length + 12));
            var name = Name(chunk[4..]);
            if (PngChunks.Contains(name)) result.Write(chunk);
            if (name == "IEND") return result.ToArray(); // Was danach kommt, gehört nicht zum Bild.
            i += chunk.Length;
        }
    }

    private static byte[] Jpeg(ReadOnlySpan<byte> d)
    {
        var result = new MemoryStream(d.Length);
        result.Write(d[..2]);
        var orientation = 0;
        var hasOrientation = false;
        for (var i = 2; ;)
        {
            if (d[i] != 0xFF) throw new InvalidDataException(T("Die Bilddatei ist beschädigt."));
            var marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; } // Füllbyte
            if (marker == 0xD9)
            {
                result.Write([0xFF, 0xD9]);
                return result.ToArray(); // Handys hängen hier Videos oder weitere Bilder an.
            }
            var segment = d.Slice(i, 2 + BinaryPrimitives.ReadUInt16BigEndian(d[(i + 2)..]));
            var body = segment[4..];
            i += segment.Length;
            if (marker == 0xE1 && body.StartsWith("Exif\0\0"u8) && orientation == 0) orientation = Orientation(body[6..]);
            // Drehung vor den Bilddaten wieder einsetzen, sonst liegen Handyfotos auf der Seite.
            if (!hasOrientation && orientation is > 1 and <= 8 && marker is not (>= 0xE0 and <= 0xEF or 0xFE))
            {
                result.Write([0xFF, 0xE1, 0, 34, .. "Exif\0\0"u8, .. "MM"u8, 0, 42, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0]);
                hasOrientation = true;
            }
            var keep = marker switch
            {
                0xE0 => body.StartsWith("JFIF\0"u8),
                0xE2 => body.StartsWith("ICC_PROFILE\0"u8),
                0xEE => body.StartsWith("Adobe"u8),
                >= 0xE0 and <= 0xEF or 0xFE => false,
                _ => true,
            };
            if (keep && marker == 0xE0 && segment.Length > 18) result.Write([0xFF, 0xE0, 0, 16, .. body[..12], 0, 0]); // Ohne eingebettetes Vorschaubild.
            else if (keep) result.Write(segment);
            if (marker != 0xDA) continue;

            var start = i; // Hinter SOS folgen die Bilddaten ohne Längenangabe bis zur nächsten echten Marke.
            while (!(d[i] == 0xFF && d[i + 1] is not (0 or >= 0xD0 and <= 0xD7 or 0xFF))) i++;
            result.Write(d[start..i]);
        }
    }

    /// <summary>Liest nur die Drehung aus den Exif-Daten.</summary>
    private static int Orientation(ReadOnlySpan<byte> tiff)
    {
        try
        {
            var little = tiff[0] == 'I';
            var directory = checked((int)U32(tiff[4..], little));
            var count = U16(tiff[directory..], little);
            for (var i = 0; i < count; i++)
            {
                var entry = tiff.Slice(directory + 2 + i * 12, 12);
                if (U16(entry, little) == 0x0112) return U16(entry[8..], little);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or OverflowException) { }
        return 0;

        static ushort U16(ReadOnlySpan<byte> s, bool little) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        static uint U32(ReadOnlySpan<byte> s, bool little) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
    }

    private static byte[] Gif(ReadOnlySpan<byte> d)
    {
        var result = new MemoryStream(d.Length);
        var i = 13 + Palette(d[10]);
        result.Write(d[..i]);
        while (true)
        {
            var start = i;
            switch (d[i])
            {
                case 0x3B:
                    result.WriteByte(0x3B);
                    return result.ToArray();
                case 0x2C:
                    i += 10 + Palette(d[i + 9]) + 1;
                    SkipBlocks(d, ref i);
                    result.Write(d[start..i]);
                    break;
                case 0x21:
                    var label = d[i + 1];
                    // Von den Anwendungsdaten zählt nur, wie oft die Animation läuft.
                    var keep = label is 0xF9 or 0x01 || (label == 0xFF && (d[(i + 3)..].StartsWith("NETSCAPE2.0"u8) || d[(i + 3)..].StartsWith("ANIMEXTS1.0"u8)));
                    i += 2;
                    SkipBlocks(d, ref i);
                    if (keep) result.Write(d[start..i]);
                    break;
                default: throw new InvalidDataException(T("Die Bilddatei ist beschädigt."));
            }
        }

        static int Palette(byte flags) => (flags & 0x80) == 0 ? 0 : 3 << ((flags & 7) + 1);

        static void SkipBlocks(ReadOnlySpan<byte> d, ref int i)
        {
            while (d[i] != 0) i += d[i] + 1;
            i++;
        }
    }

    private static byte[] Webp(ReadOnlySpan<byte> d)
    {
        var result = new MemoryStream(d.Length);
        result.Write(d[..12]);
        var end = Math.Min(d.Length, checked((int)BinaryPrimitives.ReadUInt32LittleEndian(d[4..]) + 8));
        for (var i = 12; i + 8 <= end;)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(d[(i + 4)..]));
            var chunk = d.Slice(i, checked(8 + length));
            i += chunk.Length + (length & 1);
            var name = Name(chunk);
            if (!WebpChunks.Contains(name)) continue;
            if (name == "VP8X")
            {
                var header = chunk.ToArray();
                header[8] &= unchecked((byte)~0x0C); // Exif und XMP sind nicht mehr dabei.
                result.Write(header);
            }
            else result.Write(chunk);
            if ((length & 1) == 1) result.WriteByte(0);
        }
        if (result.Length == 12) throw new InvalidDataException(T("Die Bilddatei ist beschädigt."));
        var clean = result.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(clean.AsSpan(4), (uint)(clean.Length - 8));
        return clean;
    }

    private static string Name(ReadOnlySpan<byte> bytes) => System.Text.Encoding.Latin1.GetString(bytes[..4]);
}
