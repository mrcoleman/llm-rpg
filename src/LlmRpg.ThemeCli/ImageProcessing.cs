using System.Buffers.Binary;
using System.IO.Compression;
using LlmRpg.Core.Themes;

namespace LlmRpg.ThemeCli;

/// <summary>Pixel-level alpha statistics of a generated PNG.</summary>
internal sealed record PngAssetStats(
    int Width,
    int Height,
    string Mode,
    bool AlphaChannel,
    int AlphaMin,
    int AlphaMax,
    double TransparentFraction);

/// <summary>Raised when a generated asset violates its required alpha contract.</summary>
internal sealed class AlphaValidationException(string message) : Exception(message);

/// <summary>A decoded 8-bit RGBA image buffer.</summary>
internal sealed class RgbaImage(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public byte[] Pixels { get; } = new byte[checked(width * height * 4)];

    public int Offset(int x, int y) => ((y * Width) + x) * 4;
}

/// <summary>
/// Self-contained PNG decode/encode + alpha validation/normalization and
/// deterministic border-piece slicing for the theme CLI. Supports the 8-bit
/// non-interlaced PNGs produced by the image endpoint (gray, RGB, indexed,
/// gray+alpha, RGBA) and always writes 8-bit RGBA PNGs.
/// </summary>
internal static class PngAssetProcessor
{
    private const double MinTransparentFraction = 0.01;
    // POI markers are 3D billboards: a dark-but-opaque backdrop square is not
    // acceptable even though it technically has an alpha channel at the edges.
    private const double MinPoiMarkerTransparentFraction = 0.25;
    private const double MinBorderCenterTransparentFraction = 0.50;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// Validates a generated image against its spec's alpha requirements and
    /// re-encodes alpha-required assets as 8-bit RGBA PNGs (color type 6).
    /// Returns the bytes to save plus their alpha statistics.
    /// </summary>
    public static (byte[] Bytes, PngAssetStats Stats) PrepareForSave(byte[] pngBytes, ThemeAssetSpec spec)
    {
        RgbaImage image = Decode(pngBytes);
        PngAssetStats stats = ComputeStats(image);

        if (spec.RequiresAlpha)
        {
            double minTransparent = string.Equals(spec.Kind, "poi_marker", StringComparison.Ordinal)
                ? MinPoiMarkerTransparentFraction
                : MinTransparentFraction;
            if (!stats.AlphaChannel || stats.TransparentFraction < minTransparent)
            {
                string sourceMode = PngInfo.TryParse(pngBytes)?.Mode ?? stats.Mode;
                throw new AlphaValidationException(
                    $"expected a transparent alpha background, got {sourceMode} with transparent fraction {stats.TransparentFraction:F3}");
            }

            if (string.Equals(spec.Kind, "ui_card_border", StringComparison.Ordinal))
            {
                ValidateBorderCenter(image);
            }

            return (EncodeRgba(image), stats);
        }

        return (pngBytes, stats);
    }

    /// <summary>Validates that an existing border source has alpha + a transparent center before slicing it.</summary>
    public static void ValidateBorderSource(byte[] sourcePngBytes)
    {
        RgbaImage image = Decode(sourcePngBytes);
        PngAssetStats stats = ComputeStats(image);
        if (!stats.AlphaChannel || stats.TransparentFraction < MinTransparentFraction)
        {
            throw new AlphaValidationException(
                $"border source has no transparent alpha background (transparent fraction {stats.TransparentFraction:F3}) — regenerate ui/card_border.png");
        }

        ValidateBorderCenter(image);
    }

    private static void ValidateBorderCenter(RgbaImage image)
    {
        double centerTransparent = ComputeCenterTransparentFraction(image);
        if (centerTransparent < MinBorderCenterTransparentFraction)
        {
            throw new AlphaValidationException(
                $"border center is not transparent enough ({centerTransparent:F3} < {MinBorderCenterTransparentFraction:F2}) — regenerate ui/card_border.png");
        }
    }

    /// <summary>Decodes and inspects PNG bytes without modifying them.</summary>
    public static PngAssetStats Inspect(byte[] pngBytes) => ComputeStats(Decode(pngBytes));

    /// <summary>Decodes a generated PNG and box-resamples it to the target cell size.</summary>
    public static RgbaImage DecodeAndResize(byte[] pngBytes, int width, int height)
    {
        RgbaImage source = Decode(pngBytes);
        if (source.Width == width && source.Height == height)
        {
            return source;
        }
        return Resize(source, width, height);
    }

    /// <summary>
    /// Prepares one individual tileset surface texture for saving: resamples
    /// the generated image to the spec dimensions. Seamlessness comes from the
    /// image model's circular generation mode (sd-server --circular); do not
    /// apply ramp-based edge correction here because it distorts interior detail
    /// and stacks horizontal/vertical corrections into corner artifacts.
    /// </summary>
    public static (byte[] Bytes, PngAssetStats Stats) PrepareSurfaceTexture(byte[] pngBytes, ThemeAssetSpec spec)
    {
        RgbaImage image = DecodeAndResize(pngBytes, spec.Width, spec.Height);
        return (EncodeRgba(image), ComputeStats(image));
    }

    private static RgbaImage Resize(RgbaImage source, int width, int height)
    {
        RgbaImage dest = new(width, height);
        double scaleX = source.Width / (double)width;
        double scaleY = source.Height / (double)height;
        for (int y = 0; y < height; y++)
        {
            int sy0 = Math.Clamp((int)Math.Floor(y * scaleY), 0, source.Height - 1);
            int sy1 = Math.Clamp((int)Math.Ceiling((y + 1) * scaleY), sy0 + 1, source.Height);
            for (int x = 0; x < width; x++)
            {
                int sx0 = Math.Clamp((int)Math.Floor(x * scaleX), 0, source.Width - 1);
                int sx1 = Math.Clamp((int)Math.Ceiling((x + 1) * scaleX), sx0 + 1, source.Width);
                long r = 0, g = 0, b = 0, a = 0;
                int count = 0;
                for (int sy = sy0; sy < sy1; sy++)
                {
                    for (int sx = sx0; sx < sx1; sx++)
                    {
                        int o = source.Offset(sx, sy);
                        r += source.Pixels[o];
                        g += source.Pixels[o + 1];
                        b += source.Pixels[o + 2];
                        a += source.Pixels[o + 3];
                        count++;
                    }
                }
                int d = dest.Offset(x, y);
                dest.Pixels[d] = (byte)((r + count / 2) / count);
                dest.Pixels[d + 1] = (byte)((g + count / 2) / count);
                dest.Pixels[d + 2] = (byte)((b + count / 2) / count);
                dest.Pixels[d + 3] = (byte)((a + count / 2) / count);
            }
        }
        return dest;
    }

    private static byte ClampByte(double value) =>
        (byte)Math.Clamp((int)Math.Round(value), 0, 255);

    /// <summary>
    /// Slices one border piece from the generated card-border source image,
    /// scaling the 512×512 crop definition to the source's actual dimensions
    /// and writing an RGBA PNG.
    /// </summary>
    public static byte[] SliceBorderPiece(byte[] sourcePngBytes, CardBorderPiece piece)
    {
        RgbaImage source = Decode(sourcePngBytes);
        int sourceSize = ThemeAssetPlanner.CardBorderSourceSize;
        int x0 = Math.Clamp((int)Math.Floor(piece.X * source.Width / (double)sourceSize), 0, source.Width - 1);
        int y0 = Math.Clamp((int)Math.Floor(piece.Y * source.Height / (double)sourceSize), 0, source.Height - 1);
        int x1 = Math.Clamp((int)Math.Ceiling((piece.X + piece.Width) * source.Width / (double)sourceSize), x0 + 1, source.Width);
        int y1 = Math.Clamp((int)Math.Ceiling((piece.Y + piece.Height) * source.Height / (double)sourceSize), y0 + 1, source.Height);

        int width = x1 - x0;
        int height = y1 - y0;
        RgbaImage crop = new(width, height);
        for (int y = 0; y < height; y++)
        {
            int srcStart = source.Offset(x0, y0 + y);
            int dstStart = crop.Offset(0, y);
            Buffer.BlockCopy(source.Pixels, srcStart, crop.Pixels, dstStart, width * 4);
        }

        return EncodeRgba(crop);
    }

    // ── PNG codec (8-bit, non-interlaced) ───────────────────────────────

    private static RgbaImage Decode(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(PngSignature))
        {
            throw new InvalidOperationException("response is not a PNG file.");
        }

        int width = 0, height = 0;
        byte bitDepth = 0, colorType = 0, compression = 0, filter = 0, interlace = 0;
        byte[]? palette = null;
        byte[]? transparency = null;
        using var idat = new MemoryStream();

        int pos = 8;
        while (pos + 8 <= png.Length)
        {
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(pos, 4)));
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            int dataStart = pos + 8;
            if (length < 0 || dataStart + length + 4 > png.Length)
            {
                throw new InvalidOperationException($"malformed PNG chunk '{type}'.");
            }

            ReadOnlySpan<byte> data = png.AsSpan(dataStart, length);
            switch (type)
            {
                case "IHDR":
                    if (length < 13) throw new InvalidOperationException("malformed PNG IHDR chunk.");
                    width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data[..4]));
                    height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4)));
                    bitDepth = data[8];
                    colorType = data[9];
                    compression = data[10];
                    filter = data[11];
                    interlace = data[12];
                    break;
                case "PLTE":
                    palette = data.ToArray();
                    break;
                case "tRNS":
                    transparency = data.ToArray();
                    break;
                case "IDAT":
                    idat.Write(data);
                    break;
                case "IEND":
                    pos = png.Length;
                    continue;
            }

            pos = dataStart + length + 4;
        }

        if (width <= 0 || height <= 0) throw new InvalidOperationException("PNG has no valid dimensions.");
        if (bitDepth != 8) throw new InvalidOperationException($"unsupported PNG bit depth {bitDepth} (expected 8).");
        if (compression != 0 || filter != 0) throw new InvalidOperationException("unsupported PNG compression/filter method.");
        if (interlace != 0) throw new InvalidOperationException("interlaced PNGs are not supported.");

        int channels = colorType switch
        {
            0 => 1, // gray
            2 => 3, // RGB
            3 => 1, // indexed
            4 => 2, // gray + alpha
            6 => 4, // RGBA
            _ => throw new InvalidOperationException($"unsupported PNG color type {colorType}."),
        };
        if (colorType == 3 && (palette is null || palette.Length < 3))
        {
            throw new InvalidOperationException("indexed PNG is missing its palette.");
        }

        int stride = checked(width * channels);
        int expectedRaw = checked((stride + 1) * height);
        byte[] raw = new byte[expectedRaw];

        idat.Position = 0;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true))
        {
            int read = 0;
            while (read < raw.Length)
            {
                int n = zlib.Read(raw, read, raw.Length - read);
                if (n == 0) break;
                read += n;
            }

            if (read != raw.Length)
            {
                throw new InvalidOperationException($"PNG image data is truncated ({read}/{raw.Length} bytes).");
            }
        }

        RgbaImage image = new(width, height);
        byte[] prevRow = new byte[stride];
        byte[] curRow = new byte[stride];
        int bpp = channels;

        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (stride + 1);
            byte filterType = raw[rowStart];
            Buffer.BlockCopy(raw, rowStart + 1, curRow, 0, stride);
            UnfilterRow(filterType, curRow, prevRow, bpp);

            for (int x = 0; x < width; x++)
            {
                byte r, g, b, a;
                int i = x * channels;
                switch (colorType)
                {
                    case 0:
                        r = g = b = curRow[i];
                        a = 255;
                        if (transparency is { Length: >= 2 }
                            && curRow[i] == transparency[1]
                            && (transparency[0] == 0))
                        {
                            a = 0;
                        }
                        break;
                    case 2:
                        r = curRow[i];
                        g = curRow[i + 1];
                        b = curRow[i + 2];
                        a = 255;
                        if (transparency is { Length: >= 6 })
                        {
                            ushort tr = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(0, 2));
                            ushort tg = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(2, 2));
                            ushort tb = BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(4, 2));
                            if (r == tr && g == tg && b == tb) a = 0;
                        }
                        break;
                    case 3:
                        int pi = curRow[i];
                        if (palette is null || pi * 3 + 2 >= palette.Length)
                        {
                            throw new InvalidOperationException($"PNG palette index {pi} is out of range.");
                        }
                        r = palette[pi * 3];
                        g = palette[pi * 3 + 1];
                        b = palette[pi * 3 + 2];
                        a = transparency is not null && pi < transparency.Length ? transparency[pi] : (byte)255;
                        break;
                    case 4:
                        r = g = b = curRow[i];
                        a = curRow[i + 1];
                        break;
                    default: // 6
                        r = curRow[i];
                        g = curRow[i + 1];
                        b = curRow[i + 2];
                        a = curRow[i + 3];
                        break;
                }

                int o = image.Offset(x, y);
                image.Pixels[o] = r;
                image.Pixels[o + 1] = g;
                image.Pixels[o + 2] = b;
                image.Pixels[o + 3] = a;
            }

            (prevRow, curRow) = (curRow, prevRow);
        }

        return image;
    }

    private static void UnfilterRow(byte filterType, byte[] cur, byte[] prev, int bpp)
    {
        switch (filterType)
        {
            case 0:
                return;
            case 1:
                for (int i = bpp; i < cur.Length; i++)
                {
                    cur[i] = (byte)(cur[i] + cur[i - bpp]);
                }
                return;
            case 2:
                for (int i = 0; i < cur.Length; i++)
                {
                    cur[i] = (byte)(cur[i] + prev[i]);
                }
                return;
            case 3:
                for (int i = 0; i < cur.Length; i++)
                {
                    int left = i >= bpp ? cur[i - bpp] : 0;
                    cur[i] = (byte)(cur[i] + ((left + prev[i]) >> 1));
                }
                return;
            case 4:
                for (int i = 0; i < cur.Length; i++)
                {
                    int a = i >= bpp ? cur[i - bpp] : 0;
                    int b = prev[i];
                    int c = i >= bpp ? prev[i - bpp] : 0;
                    cur[i] = (byte)(cur[i] + Paeth(a, b, c));
                }
                return;
            default:
                throw new InvalidOperationException($"unsupported PNG row filter {filterType}.");
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static byte[] EncodeRgba(RgbaImage image)
    {
        int stride = image.Width * 4;
        byte[] raw = new byte[(stride + 1) * image.Height];
        for (int y = 0; y < image.Height; y++)
        {
            int rowStart = y * (stride + 1);
            raw[rowStart] = 0; // filter: None
            Buffer.BlockCopy(image.Pixels, y * stride, raw, rowStart + 1, stride);
        }

        byte[] compressed;
        using (var outStream = new MemoryStream())
        {
            using (var zlib = new ZLibStream(outStream, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }

            compressed = outStream.ToArray();
        }

        using var png = new MemoryStream();
        png.Write(PngSignature);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)image.Width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)image.Height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", compressed);
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        stream.Write(len);
        byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }

    private static uint UpdateCrc(uint crc, byte[] data)
    {
        foreach (byte b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    // ── Alpha statistics ────────────────────────────────────────────────

    private static PngAssetStats ComputeStats(RgbaImage image)
    {
        long transparentPixels = 0;
        int alphaMin = 255;
        int alphaMax = 0;
        byte[] px = image.Pixels;
        for (int i = 3; i < px.Length; i += 4)
        {
            byte a = px[i];
            if (a < alphaMin) alphaMin = a;
            if (a > alphaMax) alphaMax = a;
            if (a < 128) transparentPixels++;
        }

        double total = Math.Max(1, px.Length / 4.0);
        return new PngAssetStats(
            image.Width,
            image.Height,
            "RGBA",
            alphaMin < 255,
            alphaMin,
            alphaMax,
            transparentPixels / total);
    }

    private static double ComputeCenterTransparentFraction(RgbaImage image)
    {
        // The inner central region (25% inset on each side) must be transparent
        // for the card-border overlay to show the card art through its center.
        int x0 = image.Width / 4;
        int y0 = image.Height / 4;
        int x1 = image.Width - x0;
        int y1 = image.Height - y0;
        long transparentPixels = 0;
        long totalPixels = Math.Max(1, (long)(x1 - x0) * (y1 - y0));

        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                if (image.Pixels[image.Offset(x, y) + 3] < 128) transparentPixels++;
            }
        }

        return transparentPixels / (double)totalPixels;
    }
}
