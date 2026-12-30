using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace FaceMarq.Simulator;

/// <summary>Draws the outline of nobody in particular, as a small PNG, so that pages have something to show.</summary>
internal static class Portrait
{
    private const int Width = 120, Height = 150;

    public static byte[] Draw(Random random)
    {
        var (wall, skin, shirt) = (Shade(random, 175, 215), Shade(random, 105, 160), Shade(random, 55, 120));
        var (lean, size) = (random.Next(-6, 7), 26 + random.Next(6));
        var rows = new byte[Height * (Width * 3 + 1)];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                double dx = x - 60 - lean, head = (y - 58) / 1.28, body = (y - 158) / 1.1;
                var colour = dx * dx + head * head < size * size ? skin : dx * dx / 2.2 + body * body < 52 * 52 ? shirt : wall;
                // a little darker towards the bottom, as if lit from above
                for (var c = 0; c < 3; c++) rows[y * (Width * 3 + 1) + 1 + x * 3 + c] = (byte)(colour[c] - y / 6);
            }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        (header[8], header[9]) = (8, 2);
        Chunk(png, "IHDR", header);
        using (var packed = new MemoryStream())
        {
            using (var zip = new ZLibStream(packed, CompressionLevel.Fastest, true)) zip.Write(rows);
            Chunk(png, "IDAT", packed.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static byte[] Shade(Random random, int from, int to) => [(byte)random.Next(from, to), (byte)random.Next(from, to), (byte)random.Next(from, to)];

    private static void Chunk(Stream png, string name, byte[] data)
    {
        var number = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        byte[] body = [.. Encoding.ASCII.GetBytes(name), .. data];
        png.Write(body);
        BinaryPrimitives.WriteUInt32BigEndian(number, Checksum(body));
        png.Write(number);
    }

    private static uint Checksum(byte[] data)
    {
        var sum = uint.MaxValue;
        foreach (var b in data)
        {
            sum ^= b;
            for (var i = 0; i < 8; i++) sum = (sum & 1) == 0 ? sum >> 1 : (sum >> 1) ^ 0xEDB88320;
        }
        return ~sum;
    }
}
