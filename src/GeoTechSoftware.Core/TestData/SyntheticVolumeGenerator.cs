using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.TestData;

public static class SyntheticVolumeGenerator
{
    public static Volume3D GenerateSpherePacking(int n, double targetPorosity = 0.30, int seed = 42)
    {
        var rand = new Random(seed);
        var data = new byte[(long)n * n * n];
        Array.Fill(data, (byte)200);

        long targetPores = (long)(targetPorosity * data.Length);
        long current = 0;
        int maxR = Math.Max(2, n / 20);

        for (int attempt = 0; attempt < 20000 && current < targetPores; attempt++)
        {
            int cx = rand.Next(n), cy = rand.Next(n), cz = rand.Next(n);
            int r = rand.Next(1, maxR + 1);
            for (int z = Math.Max(0, cz - r); z <= Math.Min(n - 1, cz + r); z++)
                for (int y = Math.Max(0, cy - r); y <= Math.Min(n - 1, cy + r); y++)
                    for (int x = Math.Max(0, cx - r); x <= Math.Min(n - 1, cx + r); x++)
                    {
                        int dx = x - cx, dy = y - cy, dz = z - cz;
                        if (dx * dx + dy * dy + dz * dz > r * r) continue;
                        int idx = (z * n + y) * n + x;
                        if (data[idx] != 0) { data[idx] = 0; current++; }
                    }
        }
        // Передаём физический размер вокселя 5 микрон
        return new Volume3D(n, n, n, data, voxelSizeMicrons: 5.0, name: $"synthetic-{n}^3");
    }
}