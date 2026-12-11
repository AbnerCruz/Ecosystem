using System.IO.Compression;
using System.Runtime.InteropServices;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Urbe.Client.Tests;

/// <summary>
/// Saves a captured frame as a PNG with managed code. The CI test host died (SIGSEGV, exit 139) inside the native
/// <c>sk_pngencoder_encode</c> called from the snapshot helper (crash dump of 54c8dba8c: the faulting thread's managed stack ends in
/// <c>ImageSavingHelper.SaveImage</c> ← <c>HeadlessUiTests.Snapshot</c>), so the evidence frames no longer go through the native encoder.
/// </summary>
internal static class SnapshotPng
{
    public static void Save(WriteableBitmap frame, string path)
    {
        var width = frame.PixelSize.Width; var height = frame.PixelSize.Height;
        using var locked = frame.Lock();
        var bgra = locked.Format == PixelFormat.Bgra8888;
        if (!bgra && locked.Format != PixelFormat.Rgba8888) throw new NotSupportedException("formato de pixel " + locked.Format);
        var raw = new byte[(width * 4 + 1) * height];
        var row = new byte[locked.RowBytes];
        for (var y = 0; y < height; y++)
        {
            Marshal.Copy(locked.Address + y * locked.RowBytes, row, 0, locked.RowBytes);
            var o = y * (width * 4 + 1);
            raw[o] = 0;   // filter: none
            for (var x = 0; x < width; x++)
            {
                var s = x * 4; var d = o + 1 + s;
                raw[d] = bgra ? row[s + 2] : row[s]; raw[d + 1] = row[s + 1]; raw[d + 2] = bgra ? row[s] : row[s + 2]; raw[d + 3] = row[s + 3];
            }
        }
        using var data = new MemoryStream();
        using (var z = new ZLibStream(data, CompressionLevel.Fastest, true)) z.Write(raw);
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(width)).CopyTo(ihdr, 0);
        BitConverter.GetBytes(System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(height)).CopyTo(ihdr, 4);
        ihdr[8] = 8; ihdr[9] = 6;   // 8 bits, RGBA
        Chunk(file, "IHDR", ihdr); Chunk(file, "IDAT", data.ToArray()); Chunk(file, "IEND", []);
    }

    private static void Chunk(Stream s, string type, byte[] body)
    {
        var len = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, body.Length); s.Write(len);
        var t = System.Text.Encoding.ASCII.GetBytes(type); s.Write(t); s.Write(body);
        var crc = 0xFFFFFFFFu;
        foreach (var b in t.Concat(body)) { crc ^= b; for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1; }
        var c = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(c, ~crc); s.Write(c);
    }
}
