using System;
using System.Collections.Generic;
using System.Numerics;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Simulation;

public static class VoxelTetrahedralizer
{
    private static readonly (int dx, int dy, int dz)[] CubeOffsets =
    {
        (0,0,0), (1,0,0), (1,1,0), (0,1,0),
        (0,0,1), (1,0,1), (1,1,1), (0,1,1)
    };

    private static readonly int[][] TetIndices =
    {
        new[] { 0, 1, 3, 4 },
        new[] { 1, 2, 3, 6 },
        new[] { 1, 3, 4, 6 },
        new[] { 1, 4, 5, 6 },
        new[] { 3, 4, 6, 7 }
    };

    public static TetrahedralMesh Build(Volume3D volume, bool showSolid = false, int stride = 1)
    {
        stride = Math.Max(1, stride);
        int w = volume.Width, h = volume.Height, d = volume.Depth;

        var nodeMap = new Dictionary<(int, int, int), int>(1 << 16);
        var nodes = new List<Vector3>(1 << 16);
        var tets = new List<int>(1 << 18);

        float cx = (w - 1) * 0.5f;
        float cy = (h - 1) * 0.5f;
        float cz = (d - 1) * 0.5f;
        float inv = 1f / Math.Max(1, Math.Max(w, Math.Max(h, d)) - 1);

        int GetNode(int x, int y, int z)
        {
            var key = (x, y, z);
            if (nodeMap.TryGetValue(key, out var idx)) return idx;
            idx = nodes.Count;
            nodes.Add(new Vector3((x - cx) * inv, (y - cy) * inv, (z - cz) * inv));
            nodeMap[key] = idx;
            return idx;
        }

        byte[] data = volume.Data;
        var cubeNodes = new int[8];

        for (int z = 0; z < d - 1; z += stride)
            for (int y = 0; y < h - 1; y += stride)
                for (int x = 0; x < w - 1; x += stride)
                {
                    bool isPore = data[(z * h + y) * w + x] == 0;
                    bool include = showSolid ? !isPore : isPore;
                    if (!include) continue;

                    for (int k = 0; k < 8; k++)
                    {
                        var (dx, dy, dz) = CubeOffsets[k];
                        int nx = Math.Min(x + dx * stride, w - 1);
                        int ny = Math.Min(y + dy * stride, h - 1);
                        int nz = Math.Min(z + dz * stride, d - 1);
                        cubeNodes[k] = GetNode(nx, ny, nz);
                    }

                    for (int t = 0; t < TetIndices.Length; t++)
                    {
                        var tet = TetIndices[t];
                        tets.Add(cubeNodes[tet[0]]);
                        tets.Add(cubeNodes[tet[1]]);
                        tets.Add(cubeNodes[tet[2]]);
                        tets.Add(cubeNodes[tet[3]]);
                    }
                }

        var mesh = new TetrahedralMesh
        {
            Nodes = nodes.ToArray(),
            Tetrahedra = tets.ToArray()
        };

        mesh.BuildTopology();
        mesh.ComputeGeometry();

        return mesh;
    }
    public static TetrahedralMesh BuildSmoothed(Volume3D volume, bool showSolid, int stride, int smoothIterations)
    {
        var mesh = Build(volume, showSolid, stride);
        if (smoothIterations <= 0) return mesh;
        return mesh.Smooth(smoothIterations, 0.35f);
    }
    /// <summary>
    /// Строит тетраэдры только на границе раздела фаз и на гранях куба.
    /// Дополнительно сглаживает, закрепляя узлы на гранях куба (куб не сжимается).
    /// </summary>
    public static TetrahedralMesh BuildBoundaryOnly(
        Volume3D volume, bool showSolid, int stride, int smoothingIterations, float lambda = 0.3f)
    {
        stride = Math.Max(1, stride);
        int w = volume.Width, h = volume.Height, d = volume.Depth;

        int vw = (w + stride - 1) / stride;
        int vh = (h + stride - 1) / stride;
        int vd = (d + stride - 1) / stride;

        // 1. Определяем фазу каждого вокселя (в strided сетке)
        var phase = new bool[vw * vh * vd];
        byte[] data = volume.Data;
        for (int z = 0; z < vd; z++)
            for (int y = 0; y < vh; y++)
                for (int x = 0; x < vw; x++)
                {
                    int gx = Math.Min(x * stride, w - 1);
                    int gy = Math.Min(y * stride, h - 1);
                    int gz = Math.Min(z * stride, d - 1);
                    bool isPore = data[(gz * h + gy) * w + gx] == 0;
                    phase[z * vw * vh + y * vw + x] = showSolid ? !isPore : isPore;
                }

        // 2. Отмечаем воксели: граница фазы ИЛИ грань куба
        var mark = new bool[vw * vh * vd];
        for (int z = 0; z < vd; z++)
            for (int y = 0; y < vh; y++)
                for (int x = 0; x < vw; x++)
                {
                    int idx = z * vw * vh + y * vw + x;
                    if (!phase[idx]) continue;

                    // Грань куба — включаем всегда (закрывает внешние стенки)
                    if (x == 0 || x == vw - 1 || y == 0 || y == vh - 1 || z == 0 || z == vd - 1)
                    {
                        mark[idx] = true;
                        continue;
                    }

                    // Граница раздела фаз
                    if (!phase[z * vw * vh + y * vw + (x - 1)] ||
                        !phase[z * vw * vh + y * vw + (x + 1)] ||
                        !phase[z * vw * vh + (y - 1) * vw + x] ||
                        !phase[z * vw * vh + (y + 1) * vw + x] ||
                        !phase[(z - 1) * vw * vh + y * vw + x] ||
                        !phase[(z + 1) * vw * vh + y * vw + x])
                    {
                        mark[idx] = true;
                    }
                }

        // 3. Строим тетраэдры для отмеченных вокселей
        var nodeMap = new Dictionary<(int, int, int), int>(1 << 16);
        var nodes = new List<Vector3>(1 << 16);
        var tets = new List<int>(1 << 18);

        float cx = (w - 1) * 0.5f;
        float cy = (h - 1) * 0.5f;
        float cz = (d - 1) * 0.5f;
        float inv = 1f / Math.Max(1, Math.Max(w, Math.Max(h, d)) - 1);

        int GetNode(int vx, int vy, int vz)
        {
            int gx = Math.Min(vx * stride, w - 1);
            int gy = Math.Min(vy * stride, h - 1);
            int gz = Math.Min(vz * stride, d - 1);
            var key = (gx, gy, gz);
            if (nodeMap.TryGetValue(key, out var idx)) return idx;
            idx = nodes.Count;
            nodes.Add(new Vector3((gx - cx) * inv, (gy - cy) * inv, (gz - cz) * inv));
            nodeMap[key] = idx;
            return idx;
        }

        for (int z = 0; z < vd - 1; z++)
            for (int y = 0; y < vh - 1; y++)
                for (int x = 0; x < vw - 1; x++)
                {
                    if (!mark[z * vw * vh + y * vw + x]) continue;

                    var cubeNodes = new int[8];
                    for (int k = 0; k < 8; k++)
                    {
                        var (dx, dy, dz) = CubeOffsets[k];
                        cubeNodes[k] = GetNode(x + dx, y + dy, z + dz);
                    }

                    for (int t = 0; t < TetIndices.Length; t++)
                    {
                        var tet = TetIndices[t];
                        tets.Add(cubeNodes[tet[0]]);
                        tets.Add(cubeNodes[tet[1]]);
                        tets.Add(cubeNodes[tet[2]]);
                        tets.Add(cubeNodes[tet[3]]);
                    }
                }

        var mesh = new TetrahedralMesh
        {
            Nodes = nodes.ToArray(),
            Tetrahedra = tets.ToArray()
        };
        mesh.BuildTopology();
        mesh.ComputeGeometry();

        // 4. Сглаживание с закреплением узлов на гранях куба
        if (smoothingIterations > 0 && mesh.Nodes.Length > 0)
        {
            var pinned = new bool[mesh.Nodes.Length];
            for (int i = 0; i < mesh.Nodes.Length; i++)
            {
                var p = mesh.Nodes[i];
                if (Math.Abs(Math.Abs(p.X) - 0.5f) < 1e-4f ||
                    Math.Abs(Math.Abs(p.Y) - 0.5f) < 1e-4f ||
                    Math.Abs(Math.Abs(p.Z) - 0.5f) < 1e-4f)
                    pinned[i] = true;
            }
            mesh = mesh.Smooth(smoothingIterations, lambda, pinned);
        }

        return mesh;
    }
}