using System;
using System.IO;
using System.IO.Compression;

namespace MountainHarness
{
    /// <summary>
    /// PNG RGBA8 без сторонних библиотек: фильтр строки «нет», сжатие ZLibStream из .NET.
    /// Распаковщик читает только то, что пишет кодировщик (8 бит, RGBA, без чересстрочности, все
    /// пять фильтров) — его хватает стенду, чтобы проверить, что файл не врёт.
    /// </summary>
    static class Png
    {
        static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        public static byte[] Encode(byte[] rgba, int w, int h)
        {
            var raw = new MemoryStream();
            for (int y = 0; y < h; y++)
            {
                raw.WriteByte(0);
                raw.Write(rgba, y * w * 4, w * 4);
            }
            var packed = new MemoryStream();
            using (var z = new ZLibStream(packed, CompressionLevel.SmallestSize, leaveOpen: true))
                raw.WriteTo(z);

            var o = new MemoryStream();
            o.Write(Signature);
            var ihdr = new byte[13];
            BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h);
            ihdr[8] = 8; ihdr[9] = 6; // 8 бит, RGBA
            Chunk(o, "IHDR", ihdr);
            Chunk(o, "IDAT", packed.ToArray());
            Chunk(o, "IEND", Array.Empty<byte>());
            return o.ToArray();
        }

        public static byte[] Decode(byte[] png, out int w, out int h)
        {
            for (int i = 0; i < 8; i++) if (png[i] != Signature[i]) throw new InvalidDataException("не PNG");
            int pos = 8;
            w = h = 0;
            var idat = new MemoryStream();
            while (pos < png.Length)
            {
                int len = (int)RBE(png, pos);
                string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
                if (type == "IHDR")
                {
                    w = (int)RBE(png, pos + 8); h = (int)RBE(png, pos + 12);
                    if (png[pos + 16] != 8 || png[pos + 17] != 6 || png[pos + 20] != 0)
                        throw new InvalidDataException("ждал 8 бит RGBA без чересстрочности");
                }
                else if (type == "IDAT") idat.Write(png, pos + 8, len);
                else if (type == "IEND") break;
                pos += 12 + len;
            }

            var raw = new MemoryStream();
            idat.Position = 0;
            using (var z = new ZLibStream(idat, CompressionMode.Decompress)) z.CopyTo(raw);
            var data = raw.ToArray();
            int stride = w * 4;
            var outp = new byte[h * stride];
            for (int y = 0; y < h; y++)
            {
                int f = data[y * (stride + 1)];
                int src = y * (stride + 1) + 1, dst = y * stride;
                for (int x = 0; x < stride; x++)
                {
                    int a = x >= 4 ? outp[dst + x - 4] : 0;
                    int b = y > 0 ? outp[dst - stride + x] : 0;
                    int c = x >= 4 && y > 0 ? outp[dst - stride + x - 4] : 0;
                    int v = data[src + x];
                    switch (f)
                    {
                        case 1: v += a; break;
                        case 2: v += b; break;
                        case 3: v += (a + b) / 2; break;
                        case 4:
                            int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                            v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c; break;
                    }
                    outp[dst + x] = (byte)v;
                }
            }
            return outp;
        }

        static void Chunk(Stream o, string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, (uint)data.Length); o.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            o.Write(t); o.Write(data);
            uint crc = Crc(t, 0xFFFFFFFFu);
            crc = Crc(data, crc) ^ 0xFFFFFFFFu;
            var c = new byte[4]; BE(c, 0, crc); o.Write(c);
        }

        static uint[] table;
        static uint Crc(byte[] buf, uint crc)
        {
            if (table == null)
            {
                table = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    table[n] = c;
                }
            }
            foreach (byte b in buf) crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        static void BE(byte[] b, int at, uint v) { b[at] = (byte)(v >> 24); b[at + 1] = (byte)(v >> 16); b[at + 2] = (byte)(v >> 8); b[at + 3] = (byte)v; }
        static uint RBE(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
    }
}
