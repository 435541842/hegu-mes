namespace Hegu.MES.Infrastructure;

using BitMiracle.LibJpeg.Classic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

internal static class InspectionPhoto
{
    // The camera client scales the longer edge to 1400 before submission.
    private const int MaxBytes = 2_250_000;
    private static readonly SemaphoreSlim Decoders = new(2, 2);
    private sealed class StrictErrors : jpeg_error_mgr
    {
        public override void error_exit() => throw new InvalidDataException();
        public override void emit_message(int level)
        {
            // The decoder can otherwise synthesize pixels for truncated scans.
            if (level < 0) throw new InvalidDataException();
        }
    }

    public static byte[] Parse(string encoded)
    {
        if (encoded.Length > 3_000_000) throw new Rule("照片过大");
        try { return Convert.FromBase64String(encoded); }
        catch (FormatException) { throw new Rule("照片编码无效"); }
    }

    // Skip length-delimited metadata (including EXIF thumbnails), but require
    // exactly one frame, real scan data, and EOI at the very end of the file.
    private static void CheckFrame(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is < 128 or > MaxBytes || bytes[0] != 255 || bytes[1] != 216)
            throw new InvalidDataException();
        int pos = 2, scans = 0, segments = 0;
        bool frame = false;
        while (pos < bytes.Length && ++segments <= 512)
        {
            if (bytes[pos++] != 255) break;
            while (pos < bytes.Length && bytes[pos] == 255) pos++;
            if (pos >= bytes.Length) break;
            int marker = bytes[pos++];
            if (marker == 0xd9 && pos == bytes.Length && frame && scans > 0) return;
            if (marker is 0 or >= 0xd0 and <= 0xd9 || pos + 2 > bytes.Length) break;
            int size = (bytes[pos] << 8) | bytes[pos + 1];
            if (size < 2 || pos + size > bytes.Length) break;
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                if (frame || size < 11 || bytes[pos + 2] != 8) break;
                frame = true;
            }
            else if (marker is not (0xc4 or 0xdb or 0xdd or 0xda or 0xfe or >= 0xe0 and <= 0xef)) break;
            pos += size;
            if (marker != 0xda) continue;
            if (!frame || ++scans > 32) break;
            var start = pos;
            while (pos + 1 < bytes.Length)
            {
                if (bytes[pos] != 255) { pos++; continue; }
                if (bytes[pos + 1] is not (0 or >= 0xd0 and <= 0xd7)) break;
                pos += 2;
            }
            if (pos == start) break;
        }
        throw new InvalidDataException();
    }

    public static async Task<JsonObject> Verify(byte[] file)
    {
        if (!await Decoders.WaitAsync(TimeSpan.FromSeconds(3)))
            throw new Rule("照片校验繁忙，请稍后重试", 503);
        try
        {
            CheckFrame(file);
            var time = Stopwatch.StartNew();
            using var stream = new MemoryStream(file, writable: false);
            var decoder = new jpeg_decompress_struct(new StrictErrors());
            try
            {
                decoder.Progress = new jpeg_progress_mgr();
                decoder.Progress.OnProgress += (_, _) =>
                {
                    if (time.ElapsedMilliseconds > 2500) throw new InvalidDataException();
                };
                decoder.jpeg_stdio_src(stream);
                if (decoder.jpeg_read_header(true) != ReadResult.JPEG_HEADER_OK) throw new InvalidDataException();
                var width = decoder.Image_width;
                var height = decoder.Image_height;
                if (width is <= 0 or > 4096 || height is <= 0 or > 4096 ||
                    (long)width * height > 4_194_304 || decoder.Num_components is not (1 or 3))
                    throw new Rule("照片尺寸或色彩格式超限，请重新拍摄");
                if (!decoder.jpeg_start_decompress()) throw new InvalidDataException();
                byte[][] row = [new byte[checked(width * decoder.Output_components)]];
                for (int y = 0; y < height; y++)
                    if (decoder.jpeg_read_scanlines(row, 1) != 1) throw new InvalidDataException();
                if (decoder.Output_scanline != height || !decoder.jpeg_finish_decompress())
                    throw new InvalidDataException();
                return new JsonObject
                {
                    ["width"] = width, ["height"] = height, ["bytes"] = file.Length,
                    ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(file))
                };
            }
            finally { decoder.jpeg_destroy(); }
        }
        catch (Exception e) when (e is not (Rule or OutOfMemoryException or OperationCanceledException))
        {
            throw new Rule("照片损坏或不是完整的 JPEG 图片，请重新拍摄");
        }
        finally { Decoders.Release(); }
    }
}
