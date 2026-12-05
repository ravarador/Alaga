using System.Text;
using Alaga.Web.Photos;
using SkiaSharp;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.1, task 5: an uploaded photo is kept upright, small, as a JPEG, and without the
/// camera's metadata (which can say where the photo was taken).
/// </summary>
public class PhotoProcessorTests
{
    // Where a stored point (u, v), as fractions of width and height, is shown for each EXIF
    // orientation (TIFF 6.0 tag 0x0112: which side row 0 and column 0 are on when shown).
    public static TheoryData<int, SKEncodedOrigin> Orientations => new()
    {
        { 1, SKEncodedOrigin.TopLeft },
        { 2, SKEncodedOrigin.TopRight },
        { 3, SKEncodedOrigin.BottomRight },
        { 4, SKEncodedOrigin.BottomLeft },
        { 5, SKEncodedOrigin.LeftTop },
        { 6, SKEncodedOrigin.RightTop },
        { 7, SKEncodedOrigin.RightBottom },
        { 8, SKEncodedOrigin.LeftBottom },
    };

    private static (double U, double V) Shown(int orientation, double u, double v) => orientation switch
    {
        1 => (u, v),
        2 => (1 - u, v),
        3 => (1 - u, 1 - v),
        4 => (u, 1 - v),
        5 => (v, u),
        6 => (1 - v, u),
        7 => (1 - v, 1 - u),
        8 => (v, 1 - u),
        _ => throw new ArgumentOutOfRangeException(nameof(orientation)),
    };

    [Theory]
    [MemberData(nameof(Orientations))]
    public void EachCameraOrientation_IsTurnedUpright(int orientation, SKEncodedOrigin origin)
    {
        // Stored 400 × 200: red, with a blue block near the top-left corner and a green block
        // near the top-right, so every turn and mirror puts them somewhere different.
        var upload = TestPhoto.Jpeg(400, 200, orientation);
        using (var codec = SKCodec.Create(new SKMemoryStream(upload)))
        {
            Assert.Equal(origin, codec.EncodedOrigin);
        }

        var kept = PhotoProcessor.Process(upload);

        using var bitmap = SKBitmap.Decode(kept);
        var sideways = orientation >= 5;
        Assert.Equal(sideways ? 200 : 400, bitmap.Width);
        Assert.Equal(sideways ? 400 : 200, bitmap.Height);
        AssertColourAt(bitmap, Shown(orientation, 0.1, 0.1), "blue");
        AssertColourAt(bitmap, Shown(orientation, 0.9, 0.1), "green");
        AssertColourAt(bitmap, Shown(orientation, 0.5, 0.7), "red");
    }

    [Fact]
    public void CameraMetadata_IsNotKept()
    {
        var upload = TestPhoto.Jpeg(400, 200, orientation: 6);
        Assert.Contains(TestPhoto.Secret, Encoding.ASCII.GetString(upload));

        var kept = PhotoProcessor.Process(upload);

        var text = Encoding.ASCII.GetString(kept);
        Assert.DoesNotContain(TestPhoto.Secret, text);
        Assert.DoesNotContain("Exif", text);
        using var codec = SKCodec.Create(new SKMemoryStream(kept));
        Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);
        // Already upright, so nothing would turn it a second time.
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
    }

    [Fact]
    public void ALargePhoto_IsShrunkToFit_KeepingItsShape()
    {
        var kept = PhotoProcessor.Process(TestPhoto.Jpeg(3000, 2000, orientation: 1));

        using var bitmap = SKBitmap.Decode(kept);
        Assert.Equal(PhotoProcessor.MaxSide, bitmap.Width);
        Assert.Equal(400, bitmap.Height);
    }

    [Fact]
    public void ARoomPhoto_IsKeptLarger_ThanAProfilePhoto()
    {
        // Milestone 1.4, task 2: large enough to see the children in it.
        using var bitmap = SKBitmap.Decode(PhotoProcessor.Process(TestPhoto.Jpeg(3000, 2000, orientation: 6), PhotoProcessor.ClassroomMaxSide));

        Assert.Equal((1067, PhotoProcessor.ClassroomMaxSide), (bitmap.Width, bitmap.Height));
    }

    [Fact]
    public void ASmallPhoto_IsNotEnlarged()
    {
        using var bitmap = SKBitmap.Decode(PhotoProcessor.Process(TestPhoto.Jpeg(120, 80, orientation: 1)));

        Assert.Equal(120, bitmap.Width);
        Assert.Equal(80, bitmap.Height);
    }

    [Fact]
    public void APngsClearAreas_TurnWhite_NotBlack()
    {
        using var source = new SKBitmap(new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul));
        source.Erase(SKColors.Transparent);
        byte[] png;
        using (var image = SKImage.FromBitmap(source))
        using (var data = image.Encode(SKEncodedImageFormat.Png, 100))
        {
            png = data.ToArray();
        }

        using var bitmap = SKBitmap.Decode(PhotoProcessor.Process(png));

        var pixel = bitmap.GetPixel(50, 50);
        Assert.True(pixel.Red > 240 && pixel.Green > 240 && pixel.Blue > 240, $"Expected white, got {pixel}");
    }

    [Fact]
    public void AWebPPhoto_IsAccepted()
    {
        using var source = new SKBitmap(50, 40);
        source.Erase(SKColors.Red);
        using var image = SKImage.FromBitmap(source);
        using var webp = image.Encode(SKEncodedImageFormat.Webp, 90);

        using var bitmap = SKBitmap.Decode(PhotoProcessor.Process(webp.ToArray()));

        Assert.Equal(50, bitmap.Width);
    }

    [Fact]
    public void AFileThatIsntAPhoto_IsRefused()
    {
        var refused = Assert.Throws<PhotoRefusedException>(() =>
            PhotoProcessor.Process(Encoding.UTF8.GetBytes("first name,last name\nMaya,Santos\n")));

        Assert.Equal("Choose a JPEG, PNG or WebP photo.", refused.Message);
    }

    [Fact]
    public void AGif_IsRefused()
    {
        // A 1 × 1 GIF: Alaga keeps still photos only, and a GIF may be animated.
        var gif = Convert.FromHexString("47494638396101000100800000000000FFFFFF21F90401000000002C00000000010001000002024401003B");

        Assert.Throws<PhotoRefusedException>(() => PhotoProcessor.Process(gif));
    }

    [Fact]
    public void AnEmptyFile_IsRefused()
    {
        Assert.Equal("The file is empty.", Assert.Throws<PhotoRefusedException>(() => PhotoProcessor.Process([])).Message);
    }

    [Fact]
    public void AFileOverTheLimit_IsRefused_BeforeItIsRead()
    {
        var refused = Assert.Throws<PhotoRefusedException>(() => PhotoProcessor.Process(new byte[PhotoProcessor.MaxUploadBytes + 1]));

        Assert.Equal("The photo is larger than 10 MB.", refused.Message);
    }

    private static void AssertColourAt(SKBitmap bitmap, (double U, double V) at, string expected)
    {
        var pixel = bitmap.GetPixel((int)(at.U * bitmap.Width), (int)(at.V * bitmap.Height));
        var actual = pixel.Blue > 160 && pixel.Red < 90 && pixel.Green < 90 ? "blue"
            : pixel.Green > 160 && pixel.Red < 90 && pixel.Blue < 90 ? "green"
            : pixel.Red > 160 && pixel.Green < 90 && pixel.Blue < 90 ? "red"
            : pixel.ToString();
        Assert.True(expected == actual, $"Expected {expected} at ({at.U:0.0}, {at.V:0.0}), found {actual}");
    }
}

/// <summary>
/// Test photos: a JPEG with an EXIF block saying how the camera was held and carrying a marker
/// that stands for the camera's other details, such as where the photo was taken.
/// </summary>
public static class TestPhoto
{
    public const string Secret = "SECRET-PLACE-43.65N-79.38W";

    public static byte[] Jpeg(int width, int height, int orientation)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var blue = new SKPaint { Color = SKColors.Blue };
            using var green = new SKPaint { Color = SKColors.Lime };
            canvas.DrawRect(0, 0, width * 0.2f, height * 0.2f, blue);
            canvas.DrawRect(width * 0.8f, 0, width * 0.2f, height * 0.2f, green);
        }
        byte[] jpeg;
        using (var image = SKImage.FromBitmap(bitmap))
        using (var data = image.Encode(SKEncodedImageFormat.Jpeg, 92))
        {
            jpeg = data.ToArray();
        }
        // The EXIF block goes straight after the start-of-image marker, where cameras put it.
        return [.. jpeg.Take(2), .. Exif(orientation), .. jpeg.Skip(2)];
    }

    private static byte[] Exif(int orientation)
    {
        var description = Encoding.ASCII.GetBytes(Secret + "\0");
        const int entries = 2;
        var descriptionOffset = 8 + 2 + (12 * entries) + 4;
        var tiff = new List<byte>
        {
            0x4D, 0x4D, 0x00, 0x2A, 0, 0, 0, 8, // big-endian TIFF header; first directory at 8
            0x00, entries,
            // Orientation (0x0112), SHORT, 1 value.
            0x01, 0x12, 0x00, 0x03, 0, 0, 0, 1, 0x00, (byte)orientation, 0, 0,
            // ImageDescription (0x010E), ASCII, stored after the directory.
            0x01, 0x0E, 0x00, 0x02, 0, 0, 0, (byte)description.Length, 0, 0, 0, (byte)descriptionOffset,
            0, 0, 0, 0, // no next directory
        };
        tiff.AddRange(description);
        byte[] payload = [.. Encoding.ASCII.GetBytes("Exif\0\0"), .. tiff];
        var length = payload.Length + 2;
        return [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload];
    }
}
