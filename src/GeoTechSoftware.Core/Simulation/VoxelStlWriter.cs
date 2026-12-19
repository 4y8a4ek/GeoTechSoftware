using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Simulation;

public static class VoxelStlWriter
{
    public static void Write(Volume3D vol, bool showSolid, int stride, string path)
    {
        stride = Math.Max(1, stride);
        int w = vol.Width, h = vol.Height, d = vol.Depth;

        // Центрируем модель в [-0.5, 0.5]
        float inv = 1f / Math.Max(1, Math.Max(w, Math.Max(h, d)) - 1);
        float cx = (w - 1) * 0.5f;
        float cy = (h - 1) * 0.5f;
        float cz = (d - 1) * 0.5f;

        bool IsPhase(int x, int y, int z)
        {
            // За пределами куба — пустота (false)
            if (x < 0 || x >= w || y < 0 || y >= h || z < 0 || z >= d) return false;
            bool isPore = vol.Data[(z * h + y) * w + x] == 0;
            return showSolid ? !isPore : isPore;
        }

        using var writer = new StreamWriter(path);
        writer.WriteLine("solid voxel_surface");

        // Перебираем все воксели (с шагом stride)
        for (int z = 0; z < d; z += stride)
            for (int y = 0; y < h; y += stride)
                for (int x = 0; x < w; x += stride)
                {
                    if (!IsPhase(x, y, z)) continue;

                    float x0 = (x - cx) * inv;
                    float y0 = (y - cy) * inv;
                    float z0 = (z - cz) * inv;
                    float size = stride * inv;
                    float x1 = x0 + size;
                    float y1 = y0 + size;
                    float z1 = z0 + size;

                    // Проверяем 6 соседей. Если соседа нет — грань внешняя.
                    if (!IsPhase(x + stride, y, z)) AddQuad(writer, new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x1, y0, z1));
                    if (!IsPhase(x - stride, y, z)) AddQuad(writer, new Vector3(x0, y0, z0), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x0, y1, z0));
                    if (!IsPhase(x, y + stride, z)) AddQuad(writer, new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0));
                    if (!IsPhase(x, y - stride, z)) AddQuad(writer, new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x0, y0, z1));
                    if (!IsPhase(x, y, z + stride)) AddQuad(writer, new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1));
                    if (!IsPhase(x, y, z - stride)) AddQuad(writer, new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y0, z0));
                }

        writer.WriteLine("endsolid voxel_surface");
    }

    private static void AddQuad(StreamWriter writer, Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3)
    {
        AddTriangle(writer, v0, v1, v2);
        AddTriangle(writer, v0, v2, v3);
    }

    private static void AddTriangle(StreamWriter writer, Vector3 p0, Vector3 p1, Vector3 p2)
    {
        var normal = Vector3.Normalize(Vector3.Cross(p1 - p0, p2 - p0));
        writer.WriteLine($"  facet normal {F(normal.X)} {F(normal.Y)} {F(normal.Z)}");
        writer.WriteLine("    outer loop");
        writer.WriteLine($"      vertex {F(p0.X)} {F(p0.Y)} {F(p0.Z)}");
        writer.WriteLine($"      vertex {F(p1.X)} {F(p1.Y)} {F(p1.Z)}");
        writer.WriteLine($"      vertex {F(p2.X)} {F(p2.Y)} {F(p2.Z)}");
        writer.WriteLine("    endloop");
        writer.WriteLine("  endfacet");
    }

    private static string F(float v) => v.ToString("G9", CultureInfo.InvariantCulture);
}