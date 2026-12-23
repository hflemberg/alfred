using System.Buffers.Binary;
using ImageMagick;
using UglyToad.PdfPig;

// What is sent for reading, and what the browser is shown. The original on Drive is never changed.
public sealed record Prepared(byte[] Bytes, int? Pages, bool Document);

public static class PhotoPreparer
{
    // Free tier limits of Document Intelligence: 4 MB per file and the first two pages of a PDF.
    public const int MaximumBytes = 4_000_000, PagesRead = 2;
    const int MaximumSide = 10_000, MinimumSide = 50, DisplaySide = 1600;
    // Decoding a large photo takes a lot of memory, so only one is converted at a time.
    static readonly object Converting = new();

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
    // A lack of memory or disk says nothing about the file, so that is thrown and the file is tried again.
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
                if (Math.Min(info.Width, info.Height) >= MinimumSide && Math.Max(info.Width, info.Height) <= MaximumSide
                    && Upright(bytes, format) && (format == MagickFormat.Jpeg ? CleanJpeg(bytes) : CleanPng(bytes)) is { } clean)
                    return new(clean, 1, false);
            }
            return new(Jpeg(bytes, format, MaximumSide), 1, false);
        }
        catch (MagickException e) when (e is not (MagickResourceLimitErrorException or MagickCacheErrorException)) { return null; }
    }

    // side 0 keeps a picture a browser can show as it is. Otherwise it is made no larger than that.
    public static (byte[] Bytes, string Type) ForDisplay(byte[] bytes, int side)
    {
        if (side > 0 && !IsPdf(bytes) && Format(bytes) is { } format)
        {
            var info = new MagickImageInfo(bytes, new MagickReadSettings { Format = format });
            if (Math.Max(info.Width, info.Height) > side) return (Jpeg(bytes, format, side), "image/jpeg");
        }
        return ForDisplay(bytes);
    }

    public static (byte[] Bytes, string Type) ForDisplay(byte[] bytes) => IsPdf(bytes) ? (bytes, "application/pdf") : Format(bytes) switch
    {
        MagickFormat.Jpeg => (bytes, "image/jpeg"),
        MagickFormat.Png => (bytes, "image/png"),
        MagickFormat.Gif => (bytes, "image/gif"),
        MagickFormat.WebP => (bytes, "image/webp"),
        { } other => (Jpeg(bytes, other, DisplaySide), "image/jpeg"),
        null => throw new InvalidDataException("Unknown image format")
    };

    // Removing the metadata of a rotated photo would leave it lying down, so such a photo is converted instead.
    static bool Upright(byte[] bytes, MagickFormat format)
    {
        using var image = new MagickImage();
        image.Ping(bytes, new MagickReadSettings { Format = format });
        var tag = image.GetExifProfile()?.GetValue(ExifTag.Orientation)?.Value ?? 1;
        return tag <= 1 && image.Orientation is Orientation.Undefined or Orientation.TopLeft;
    }

    // Location, camera and comments are removed without encoding the picture again. Only what is needed
    // to show the pixels is copied, so anything appended after the picture is left out too.
    // Null when the structure is not as expected.
    static byte[]? CleanJpeg(ReadOnlySpan<byte> b)
    {
        using var clean = new MemoryStream();
        clean.Write(b[..2]);
        for (var at = 2; at + 1 < b.Length;)
        {
            if (b[at] != 0xFF) return null;
            var marker = b[at + 1];
            if (marker == 0xFF) { at++; continue; }
            if (marker == 0xD9) { clean.Write(b.Slice(at, 2)); return clean.ToArray(); }
            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7) { clean.Write(b.Slice(at, 2)); at += 2; continue; }
            if (at + 4 > b.Length) return null;
            var end = at + 2 + BinaryPrimitives.ReadUInt16BigEndian(b[(at + 2)..]);
            if (end < at + 4 || end > b.Length) return null;
            var data = b[(at + 4)..end];
            // Application segments and comments hold metadata, except the colour information.
            var keep = marker is not (>= 0xE0 and <= 0xEF or 0xFE)
                || marker == 0xE0 && data.StartsWith("JFIF\0"u8)
                || marker == 0xE2 && data.StartsWith("ICC_PROFILE\0"u8)
                || marker == 0xEE && data.StartsWith("Adobe"u8);
            if (keep) clean.Write(b[at..end]);
            at = end;
            if (marker != 0xDA) continue;
            // Compressed data runs to the next marker.
            while (at + 1 < b.Length && !(b[at] == 0xFF && b[at + 1] is not (0x00 or 0xFF or >= 0xD0 and <= 0xD7))) at++;
            clean.Write(b[end..at]);
        }
        return null;
    }

    static byte[]? CleanPng(ReadOnlySpan<byte> b)
    {
        using var clean = new MemoryStream();
        clean.Write(b[..8]);
        for (var at = 8; at + 12 <= b.Length;)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(b[at..]);
            if (length > b.Length - at - 12) return null;
            var chunk = b.Slice(at, 12 + (int)length);
            var type = System.Text.Encoding.ASCII.GetString(chunk.Slice(4, 4));
            if (type is "IHDR" or "PLTE" or "IDAT" or "IEND" or "tRNS" or "gAMA" or "cHRM" or "sRGB" or "iCCP" or "sBIT" or "bKGD" or "pHYs")
                clean.Write(chunk);
            if (type == "IEND") return clean.ToArray();
            at += chunk.Length;
        }
        return null;
    }

    static byte[] Jpeg(byte[] bytes, MagickFormat format, int side)
    {
        lock (Converting) return Encode(bytes, format, (uint)side);
    }

    static byte[] Encode(byte[] bytes, MagickFormat format, uint side)
    {
        using var image = new MagickImage(bytes, new MagickReadSettings { Format = format });
        image.AutoOrient();
        image.BackgroundColor = MagickColors.White;
        image.Alpha(AlphaAction.Remove);
        // Also drops camera metadata such as the location.
        image.Strip();
        if (Math.Max(image.Width, image.Height) > side) image.Resize(side, side);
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
