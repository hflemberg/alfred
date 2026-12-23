using ImageMagick;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Writer;

// Conversion of large and unusual files, and PDF page counts. All files are generated or synthetic.
static class PhotoChecks
{
    static void Require(bool result, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(result))] string? check = null)
    { if (!result) throw new Exception("Photo check failed: " + check); }

    public static byte[] Pdf(int pages)
    {
        var builder = new PdfDocumentBuilder();
        for (var i = 0; i < pages; i++) builder.AddPage(PageSize.A4);
        return builder.Build();
    }

    // Random noise does not compress, so this is a PNG well over the analyzer's limit.
    public static byte[] Large()
    {
        var pixels = new byte[1600 * 1200 * 3];
        new Random(1).NextBytes(pixels);
        using var image = new MagickImage();
        image.ReadPixels(pixels, new PixelReadSettings(1600, 1200, StorageType.Char, "RGB"));
        return image.ToByteArray(MagickFormat.Png);
    }

    static byte[] Small(MagickFormat format)
    {
        using var image = new MagickImage(MagickColors.White, 80, 120);
        return image.ToByteArray(format);
    }

    public static byte[] Heic() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Images", "a.heic"));
    static bool Jpeg(byte[] bytes) => bytes is [0xFF, 0xD8, ..];

    static string Pixels(byte[] bytes) { using var image = new MagickImage(bytes); return image.Signature; }

    // A synthetic location in every place a camera or editor may put one.
    static void Metadata()
    {
        foreach (var format in new[] { MagickFormat.Jpeg, MagickFormat.Png })
        {
            var pixels = new byte[120 * 80 * 3];
            new Random(2).NextBytes(pixels);
            using var image = new MagickImage();
            image.ReadPixels(pixels, new PixelReadSettings(120, 80, StorageType.Char, "RGB"));
            var exif = new ExifProfile();
            exif.SetValue(ExifTag.GPSLatitude, [new Rational(55), new Rational(40), new Rational(0)]);
            exif.SetValue(ExifTag.GPSLatitudeRef, "N");
            exif.SetValue(ExifTag.Make, "SecretCamera");
            image.SetProfile(exif);
            image.Comment = "SecretComment";
            var original = image.ToByteArray(format);
            byte[] bytes = [.. original, .. "SecretTrailer"u8];
            bool Carries(byte[] data) => new[] { "SecretCamera", "SecretComment", "SecretTrailer", "Exif" }
                .Any(word => System.Text.Encoding.Latin1.GetString(data).Contains(word));
            Require(Carries(bytes));
            var sent = PhotoPreparer.ForAnalysis(bytes)!.Bytes;
            Require(!Carries(sent) && Pixels(sent) == Pixels(original));
            using var read = new MagickImage(sent);
            Require(read.GetExifProfile() == null && read.Comment == null);

            // A rotated photo is turned upright before its orientation is removed.
            exif.SetValue(ExifTag.Orientation, (ushort)6);
            image.SetProfile(exif);
            image.Orientation = ImageMagick.Orientation.RightTop;
            var turned = PhotoPreparer.ForAnalysis(image.ToByteArray(format))!.Bytes;
            using var upright = new MagickImage(turned);
            Require(!Carries(turned) && upright is { Width: 80, Height: 120 });
        }
    }

    public static void Run()
    {
        var png = Small(MagickFormat.Png);
        // Files the service accepts keep their pixels, without being encoded again.
        Require(PhotoPreparer.ForAnalysis(png) is { Pages: 1 } same && Pixels(same.Bytes) == Pixels(png));
        Metadata();

        var large = Large();
        Require(large.Length > 4_000_000);
        var shrunk = PhotoPreparer.ForAnalysis(large);
        Require(shrunk is { } && Jpeg(shrunk.Bytes) && shrunk.Bytes.Length <= PhotoPreparer.MaximumBytes);

        foreach (var bytes in new[] { Heic(), Small(MagickFormat.Tiff), Small(MagickFormat.Bmp), Small(MagickFormat.Gif), Small(MagickFormat.WebP) })
            Require(PhotoPreparer.ForAnalysis(bytes) is { } converted && Jpeg(converted.Bytes));
        Require(Jpeg(PhotoPreparer.ForDisplay(Heic()).Bytes) && PhotoPreparer.ForDisplay(png).Type == "image/png");
        Require(PhotoPreparer.ForDisplay(Pdf(1)).Type == "application/pdf");

        var pdf = Pdf(3);
        Require(PhotoPreparer.ForAnalysis(pdf) is { Pages: 3, Document: true } document && document.Bytes == pdf);
        // Anything else is refused before an image library interprets it.
        Require(PhotoPreparer.ForAnalysis([1, 2, 3]) is null);
        Require(PhotoPreparer.ForAnalysis("<svg xmlns='http://www.w3.org/2000/svg'/>"u8.ToArray()) is null);
        var hugePdf = new byte[PhotoPreparer.MaximumBytes + 1];
        "%PDF-1.7"u8.CopyTo(hugePdf);
        Require(PhotoPreparer.ForAnalysis(hugePdf) is null);
    }
}
