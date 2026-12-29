using System;
using System.IO;
using System.Text;

namespace Nucleus.Pure.Terrain
{
    /// <summary>
    /// Binary serializer for <see cref="TerrainGrid"/> (<c>.dem</c>, magic <c>NUCDEM01</c>).
    /// Compact (~1.3 MB Heartland 82x82 km, ~2.6 MB Ignus 164x82 km, ~5.1 MB Inland 164x164 km @ 100 m), fast (<c>Buffer.BlockCopy</c>), zero external dependencies.
    /// </summary>
    public static class TerrainFile
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("NUCDEM01");
        public const int FormatVersion = 1;
        private const int ChunkBytes = 65536;

        public static void Save(Stream stream, TerrainGrid grid)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));
            if (grid == null) throw new ArgumentNullException(nameof(grid));

            using (var bw = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(Magic);
                bw.Write(FormatVersion);
                bw.Write(grid.MapName ?? "");
                bw.Write(grid.OriginX);
                bw.Write(grid.OriginZ);
                bw.Write(grid.CellSize);
                bw.Write(grid.Width);
                bw.Write(grid.Height);

                ushort[] data = grid.RawData;
                int totalBytes = data.Length * sizeof(ushort);
                byte[] buf = new byte[Math.Min(ChunkBytes, totalBytes)];
                int offset = 0;
                while (offset < totalBytes)
                {
                    int n = Math.Min(buf.Length, totalBytes - offset);
                    Buffer.BlockCopy(data, offset, buf, 0, n);
                    bw.Write(buf, 0, n);
                    offset += n;
                }
                bw.Flush();
            }
        }

        public static bool TryLoad(Stream stream, out TerrainGrid grid, out string error)
        {
            grid = null;
            error = null;
            if (stream == null)
            {
                error = "null stream";
                return false;
            }
            try
            {
                using (var br = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true))
                {
                    byte[] header = br.ReadBytes(Magic.Length);
                    if (header.Length != Magic.Length)
                    {
                        error = "truncated header";
                        return false;
                    }
                    for (int i = 0; i < Magic.Length; i++)
                    {
                        if (header[i] != Magic[i])
                        {
                            error = "bad magic";
                            return false;
                        }
                    }
                    int version = br.ReadInt32();
                    if (version != FormatVersion)
                    {
                        error = "unsupported version " + version;
                        return false;
                    }
                    string mapName = br.ReadString();
                    double originX = br.ReadDouble();
                    double originZ = br.ReadDouble();
                    float cellSize = br.ReadSingle();
                    int width = br.ReadInt32();
                    int height = br.ReadInt32();
                    if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || !(cellSize > 0f))
                    {
                        error = "invalid grid dimensions";
                        return false;
                    }
                    long count = (long)width * height;
                    if (count > 64_000_000)
                    {
                        error = "grid too large";
                        return false;
                    }

                    var data = new ushort[count];
                    int totalBytes = data.Length * sizeof(ushort);
                    byte[] buf = new byte[Math.Min(ChunkBytes, totalBytes)];
                    int offset = 0;
                    while (offset < totalBytes)
                    {
                        int want = Math.Min(buf.Length, totalBytes - offset);
                        int got = br.Read(buf, 0, want);
                        if (got <= 0)
                        {
                            error = "truncated height payload";
                            return false;
                        }
                        // Ensure we copy even bytes if stream returns odd chunk.
                        if ((got & 1) != 0 && offset + got < totalBytes)
                        {
                            int extra = br.ReadByte();
                            buf[got++] = (byte)extra;
                        }
                        Buffer.BlockCopy(buf, 0, data, offset, got);
                        offset += got;
                    }

                    grid = new TerrainGrid(mapName, originX, originZ, cellSize, width, height, data);
                    return true;
                }
            }
            catch (Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }
    }
}
