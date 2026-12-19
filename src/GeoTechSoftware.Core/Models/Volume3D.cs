namespace GeoTechSoftware.Core.Models;

public enum Axis { X, Y, Z }

public sealed class Volume3D
{
    public int Width { get; }
    public int Height { get; }
    public int Depth { get; }
    public byte[] Data { get; }
    public double VoxelSizeMicrons { get; }
    public string Name { get; }

    public Volume3D(int w, int h, int d, byte[] data, double voxelSizeMicrons = 1.0, string name = "volume")
    {
        if (w <= 0 || h <= 0 || d <= 0) throw new ArgumentException("Размеры должны быть положительными");
        if (data.LongLength != (long)w * h * d)
            throw new ArgumentException($"Длина данных {data.LongLength} != {w}*{h}*{d}");
        Width = w; Height = h; Depth = d; Data = data;
        VoxelSizeMicrons = voxelSizeMicrons; Name = name;
    }

    public byte this[int x, int y, int z] => Data[(z * Height + y) * Width + x];
    public int Index(int x, int y, int z) => (z * Height + y) * Width + x;
    public long TotalVoxels => (long)Width * Height * Depth;
    public bool IsPore(int x, int y, int z) => Data[(z * Height + y) * Width + x] == 0;

    public Volume3D Subsample(int factor)
    {
        if (factor < 2) return this;
        int nw = Math.Max(1, Width / factor);
        int nh = Math.Max(1, Height / factor);
        int nd = Math.Max(1, Depth / factor);
        var data = new byte[nw * nh * nd];
        for (int z = 0; z < nd; z++)
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                    data[(z * nh + y) * nw + x] = this[x * factor, y * factor, z * factor];
        return new Volume3D(nw, nh, nd, data, VoxelSizeMicrons * factor, $"{Name} ×{factor}");
    }

    public Volume3D SubsampleMajority(int factor)
    {
        if (factor < 2) return this;
        int nw = Math.Max(1, Width / factor);
        int nh = Math.Max(1, Height / factor);
        int nd = Math.Max(1, Depth / factor);
        var data = new byte[nw * nh * nd];
        for (int z = 0; z < nd; z++)
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                {
                    int poreCount = 0, total = 0;
                    for (int dz = 0; dz < factor; dz++)
                        for (int dy = 0; dy < factor; dy++)
                            for (int dx = 0; dx < factor; dx++)
                            {
                                int sx = x * factor + dx, sy = y * factor + dy, sz = z * factor + dz;
                                if ((uint)sx >= (uint)Width || (uint)sy >= (uint)Height || (uint)sz >= (uint)Depth) continue;
                                total++;
                                if (this[sx, sy, sz] == 0) poreCount++;
                            }
                    data[(z * nh + y) * nw + x] = (byte)(poreCount * 2 > total ? 0 : 255);
                }
        return new Volume3D(nw, nh, nd, data, VoxelSizeMicrons * factor, $"{Name} ×{factor}");
    }
    public Volume3D PadWithSolid(int border = 1, byte solidValue = 255)
    {
        int w = Width + 2 * border;
        int h = Height + 2 * border;
        int d = Depth + 2 * border;

        var data = new byte[w * h * d];
        Array.Fill(data, solidValue);

        for (int z = 0; z < Depth; z++)
            for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    int srcIdx = (z * Height + y) * Width + x;
                    int dstIdx = ((z + border) * h + (y + border)) * w + (x + border);
                    data[dstIdx] = Data[srcIdx];
                }

        return new Volume3D(w, h, d, data, VoxelSizeMicrons, Name + "_padded");
    }

}