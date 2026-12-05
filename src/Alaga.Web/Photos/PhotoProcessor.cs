using SkiaSharp;

namespace Alaga.Web.Photos;

/// <summary>A photo that can't be used, with a message for the person uploading it.</summary>
public sealed class PhotoRefusedException(string message) : Exception(message);

/// <summary>
/// Turns an uploaded photo into the one Alaga keeps: decoded, turned upright the way the camera
/// says it was held, shrunk to fit <see cref="MaxSide"/> pixels (or the size asked for), and saved again as a JPEG.
/// Saving again writes only the pixels, so the camera's metadata, including where the photo
/// was taken, is never kept (tested in PhotoProcessorTests).
/// </summary>
public static class PhotoProcessor
{
    public const int MaxUploadBytes = 10 * 1024 * 1024;

    /// <summary>A profile photo's longest side, in pixels.</summary>
    public const int MaxSide = 600;

    /// <summary>
    /// The longest side of a photo taken in a room (Milestone 1.4, task 2): large enough to see the
    /// children on a phone or a laptop, small enough to load quickly.
    /// </summary>
    public const int ClassroomMaxSide = 1600;

    public const int Quality = 85;

    /// <summary>Beyond this many pixels, decoding would use too much memory: about a 50 megapixel camera.</summary>
    private const long MaxPixels = 60_000_000;

    /// <param name="maxSide">The longest side to shrink the photo to, in pixels.</param>
    public static byte[] Process(byte[] upload, int maxSide = MaxSide)
    {
        if (upload.Length == 0)
        {
            throw new PhotoRefusedException("The file is empty.");
        }
        if (upload.Length > MaxUploadBytes)
        {
            throw new PhotoRefusedException($"The photo is larger than {MaxUploadBytes / 1024 / 1024} MB.");
        }

        using var codec = SKCodec.Create(new SKMemoryStream(upload));
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png or SKEncodedImageFormat.Webp))
        {
            throw new PhotoRefusedException("Choose a JPEG, PNG or WebP photo.");
        }
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            throw new PhotoRefusedException("The photo has too many pixels. Choose a smaller one.");
        }

        using var decoded = SKBitmap.Decode(codec)
            ?? throw new PhotoRefusedException("The photo couldn't be read. Choose another one.");
        using var upright = Upright(decoded, codec.EncodedOrigin);

        var scale = Math.Min(1.0, (double)maxSide / Math.Max(upright.Width, upright.Height));
        var width = Math.Max(1, (int)Math.Round(upright.Width * scale));
        var height = Math.Max(1, (int)Math.Round(upright.Height * scale));
        using var resized = scale < 1.0
            ? upright.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))
            : upright.Copy();

        // JPEG has no transparency: a PNG's clear areas would turn black, so lay it on white.
        using var flat = new SKBitmap(resized.Width, resized.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            using var picture = SKImage.FromBitmap(resized);
            canvas.DrawImage(picture, 0, 0, SKSamplingOptions.Default, null);
        }
        using var image = SKImage.FromBitmap(flat);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, Quality);
        return data.ToArray();
    }

    /// <summary>
    /// The bitmap turned the way EXIF's orientation tag says (TIFF 6.0 / EXIF 2.3, tag 0x0112):
    /// each case maps the stored pixel (x, y) to where it is shown.
    /// </summary>
    public static SKBitmap Upright(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return bitmap.Copy();
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        float w = bitmap.Width, h = bitmap.Height;
        var result = new SKBitmap(swap ? bitmap.Height : bitmap.Width, swap ? bitmap.Width : bitmap.Height);
        using var canvas = new SKCanvas(result);
        // Canvas calls apply to points last-first: the final call below acts on the pixel first.
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: // mirrored: (w - x, y)
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight: // turned 180°: (w - x, h - y)
                canvas.Translate(w, h);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft: // flipped: (x, h - y)
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop: // transposed: (y, x)
                canvas.Scale(-1, 1);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightTop: // turned 90° clockwise: (h - y, x)
                canvas.Translate(h, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom: // transverse: (h - y, w - x)
                canvas.Translate(h, w);
                canvas.Scale(1, -1);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.LeftBottom: // turned 90° counter-clockwise: (y, w - x)
                canvas.Translate(0, w);
                canvas.RotateDegrees(270);
                break;
        }
        using var source = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(source, 0, 0, SKSamplingOptions.Default, null);
        return result;
    }
}
