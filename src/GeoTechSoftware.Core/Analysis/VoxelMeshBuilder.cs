using System.Numerics;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Analysis;

public static class VoxelMeshBuilder
{
    public static VoxelMesh Build(Volume3D vol, int stride, bool showSolid = false)
    {
        stride = Math.Max(1, stride);
        int w = vol.Width, h = vol.Height, d = vol.Depth;
        int vw = Math.Max(1, (w + stride - 1) / stride);
        int vh = Math.Max(1, (h + stride - 1) / stride);
        int vd = Math.Max(1, (d + stride - 1) / stride);
        int totalVoxels = vw * vh * vd;

        float inv = 1f / Math.Max(1, Math.Max(w, Math.Max(h, d)) - 1);
        var data = vol.Data;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount };

        // Фаза 1: параллельно определяем, какие воксели входят в фазу
        var occupied = new bool[totalVoxels];
        Parallel.For(0, vd, options, z =>
        {
            for (int y = 0; y < vh; y++)
                for (int x = 0; x < vw; x++)
                {
                    int gx = Math.Min(x * stride, w - 1);
                    int gy = Math.Min(y * stride, h - 1);
                    int gz = Math.Min(z * stride, d - 1);
                    bool isPore = data[(gz * h + gy) * w + gx] == 0;
                    occupied[z * vw * vh + y * vw + x] = showSolid ? !isPore : isPore;
                }
        });

        // Фаза 2: последовательная нумерация (быстро)
        var nodes = new List<Vector3>(totalVoxels / 4);
        var indices = new List<(int, int, int)>(totalVoxels / 4);

        for (int iz = 0; iz < vd; iz++)
            for (int iy = 0; iy < vh; iy++)
                for (int ix = 0; ix < vw; ix++)
                {
                    if (!occupied[iz * vw * vh + iy * vw + ix]) continue;

                    int gx = Math.Min(ix * stride, w - 1);
                    int gy = Math.Min(iy * stride, h - 1);
                    int gz = Math.Min(iz * stride, d - 1);
                    nodes.Add(new Vector3(gx * inv - 0.5f, gy * inv - 0.5f, gz * inv - 0.5f));
                    indices.Add((ix, iy, iz));
                }

        if (nodes.Count == 0) return VoxelMesh.Empty;

        float voxelSize = (float)stride / Math.Max(1, Math.Max(w, Math.Max(h, d)) - 1);

        return new VoxelMesh
        {
            Nodes = nodes.ToArray(),
            Indices = indices.ToArray(),
            VoxelSize = voxelSize
        };
    }
}