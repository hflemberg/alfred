using ImageMagick;
using UglyToad.PdfPig;

// What is sent for reading, and what the browser is shown. The original on Drive is never changed.
public sealed record Prepared(byte[] Bytes, int? Pages, bool Document);

public static class PhotoPreparer
{
    // Free tier limits of Document Intelligence: 4 MB per file and the first two pages of a PDF.
    public const int MaximumBytes = 4_000_000, PagesRead = 2;
    const int MaximumSide = 10_000, MinimumSide = 50;

    static PhotoPreparer()
    {
        // Larger pictures spill to disk instead of exhausting the small app instance.
        ResourceLimits.Memory = 512UL * 1024 * 1024;
        ResourceLimits.Width = ResourceLimits.Height = 30_000;
    }

    public static bool IsPdf(ReadOnlySpan<byte> bytes) => bytes.StartsWith("%PDF-"u8);

    // The content decides the format. Only these are ever handed to the image library.
    static MagickFormat? Format(ReadOnlySpan<byte> b)
    {
        if (b is [0xFF, 0xD8, 0xFF, ..]) return MagickFormat.Jpeg;
        if (b.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return MagickFormat.Png;
        if (b.StartsWith("GIF8"u8)) return MagickFormat.Gif;
        if (b.StartsWith("BM"u8)) return MagickFormat.Bmp;
        if (b.StartsWith((ReadOnlySpan<byte>)[0x49, 0x49, 0x2A, 0x00]) || b.StartsWith((ReadOnlySpan<byte>)[0x4D, 0x4D, 0x00, 0x2A])) return MagickFormat.Tiff;
        if (b.Length < 12) return null;
        if (b.StartsWith("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return MagickFormat.WebP;
        if (!b[4..8].SequenceEqual("ftyp"u8)) return null;
        var brand = b[8..12];
        return brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) || brand.SequenceEqual("heim"u8)
            || brand.SequenceEqual("heis"u8) || brand.SequenceEqual("mif1"u8) || brand.SequenceEqual("msf1"u8) ? MagickFormat.Heic : null;
    }

    // Null when the file cannot be read: an unknown format, a damaged picture or a PDF over the size limit.
    public static Prepared? ForAnalysis(byte[] bytes)
    {
        if (IsPdf(bytes))
            return bytes.Length > MaximumBytes ? null : new(bytes, Pages(bytes), true);
        if (Format(bytes) is not { } format) return null;
        try
        {
            if (format is MagickFormat.Jpeg or MagickFormat.Png && bytes.Length <= MaximumBytes)
            {
                var info = new MagickImageInfo(bytes, new MagickReadSettings { Format = format });
                if (Math.Min(info.Width, info.Height) >= MinimumSide && Math.Max(info.Width, info.Height) <= MaximumSide)
                    return new(bytes, 1, false);
            }
            return new(Jpeg(bytes, format), 1, false);
        }
        catch (MagickException) { return null; }
    }

    public static (byte[] Bytes, string Type) ForDisplay(byte[] bytes) => IsPdf(bytes) ? (bytes, "application/pdf") : Format(bytes) switch
    {
        MagickFormat.Jpeg => (bytes, "image/jpeg"),
        MagickFormat.Png => (bytes, "image/png"),
        MagickFormat.Gif => (bytes, "image/gif"),
        MagickFormat.WebP => (bytes, "image/webp"),
        { } other => (Jpeg(bytes, other), "image/jpeg"),
        null => throw new InvalidDataException("Unknown image format")
    };

    static byte[] Jpeg(byte[] bytes, MagickFormat format)
    {
        using var image = new MagickImage(bytes, new MagickReadSettings { Format = format });
        image.AutoOrient();
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaAction.Remove);
        // Also drops camera metadata such as the location.
        image.Strip();
        if (Math.Max(image.Width, image.Height) > MaximumSide) image.Resize(MaximumSide, MaximumSide);
        if (Math.Min(image.Width, image.Height) < MinimumSide)
            image.Extent(Math.Max(image.Width, MinimumSide), Math.Max(image.Height, MinimumSide), Gravity.Center, MagickColors.White);
        image.Format = MagickFormat.Jpeg;
        image.Quality = 85;
        var result = image.ToByteArray();
        while (result.Length > MaximumBytes)
        {
            image.Resize(new Percentage(75));
            result = image.ToByteArray();
        }
        return result;
    }

    // Unknown for encrypted or damaged files. The service still decides what it can read.
    static int? Pages(byte[] bytes)
    {
        try { using var document = PdfDocument.Open(bytes); return document.NumberOfPages; }
        catch (Exception) { return null; }
    }
}
