using System.Numerics;
using Avalonia.Media;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.App.Rendering;

public static class MarchingTetrahedra
{
    private static readonly int[][] Tets =
    {
        new[]{0,1,3,7}, new[]{0,2,3,7}, new[]{0,2,6,7},
        new[]{0,4,6,7}, new[]{0,4,5,7}, new[]{0,1,5,7}
    };

    public static SurfaceMesh Extract(Volume3D vol, int stride, float[]? vel, float velMax, bool showSolid = false)
    {
        int w = vol.Width, h = vol.Height, d = vol.Depth;
        int vw = Math.Max(1, w / stride);
        int vh = Math.Max(1, h / stride);
        int vd = Math.Max(1, d / stride);

        var verts = new List<Vector3>(1 << 14);
        var tris = new List<int>(1 << 15);
        var colors = new List<Color>(1 << 15);
        var edgeCache = new Dictionary<(int, int), int>(1 << 14);

        var poreBase = Color.FromRgb(90, 200, 255);
        var solidBase = Color.FromRgb(180, 170, 150);
        var mixBase = Color.FromRgb(120, 180, 200);

        int GetVertex(int a, int b, Vector3 pa, Vector3 pb)
        {
            var key = a < b ? (a, b) : (b, a);
            if (edgeCache.TryGetValue(key, out var idx)) return idx;
            idx = verts.Count;
            verts.Add((pa + pb) * 0.5f);
            edgeCache[key] = idx;
            return idx;
        }

        var px = new Vector3[8];
        var gi = new int[8];
        var cornerIn = new int[8];

        for (int z = 0; z < vd - 1; z++)
            for (int y = 0; y < vh - 1; y++)
                for (int x = 0; x < vw - 1; x++)
                {
                    int ci = 0;
                    for (int dz = 0; dz <= 1; dz++)
                        for (int dy = 0; dy <= 1; dy++)
                            for (int dx = 0; dx <= 1; dx++)
                            {
                                int gx = Math.Min(x + dx * stride, w - 1);
                                int gy = Math.Min(y + dy * stride, h - 1);
                                int gz = Math.Min(z + dz * stride, d - 1);
                                int gidx = (gz * h + gy) * w + gx;
                                gi[ci] = gidx;
                                bool isPore = vol.Data[gidx] == 0;
                                cornerIn[ci] = showSolid ? (isPore ? 0 : 1) : (isPore ? 1 : 0);
                                px[ci] = new Vector3(x + dx, y + dy, z + dz);
                                ci++;
                            }

                    foreach (var tet in Tets)
                    {
                        int a = tet[0], b = tet[1], c = tet[2], e = tet[3];

                        int va = -1, vb = -1, vc = -1, vd2 = -1, ve = -1, vf = -1;
                        if (cornerIn[a] != cornerIn[b]) va = GetVertex(gi[a], gi[b], px[a], px[b]);
                        if (cornerIn[a] != cornerIn[c]) vb = GetVertex(gi[a], gi[c], px[a], px[c]);
                        if (cornerIn[a] != cornerIn[e]) vc = GetVertex(gi[a], gi[e], px[a], px[e]);
                        if (cornerIn[b] != cornerIn[c]) vd2 = GetVertex(gi[b], gi[c], px[b], px[c]);
                        if (cornerIn[b] != cornerIn[e]) ve = GetVertex(gi[b], gi[e], px[b], px[e]);
                        if (cornerIn[c] != cornerIn[e]) vf = GetVertex(gi[c], gi[e], px[c], px[e]);

                        int inCount = cornerIn[a] + cornerIn[b] + cornerIn[c] + cornerIn[e];
                        if (inCount == 0 || inCount == 4) continue;

                        Color baseColor = showSolid
                            ? solidBase
                            : inCount switch { 1 => poreBase, 3 => mixBase, _ => mixBase };

                        void Emit(int i0, int i1, int i2)
                        {
                            if (i0 < 0 || i1 < 0 || i2 < 0) return;
                            Color col = baseColor;
                            if (!showSolid && vel != null && velMax > 0)
                            {
                                var cen = (verts[i0] + verts[i1] + verts[i2]) / 3f;
                                int vx = Math.Clamp((int)cen.X, 0, vw - 1);
                                int vy = Math.Clamp((int)cen.Y, 0, vh - 1);
                                int vz = Math.Clamp((int)cen.Z, 0, vd - 1);
                                int vidx = ((vz * vh + vy) * vw + vx) * 3;
                                if (vidx + 2 < vel.Length)
                                {
                                    float vmag = MathF.Sqrt(
                                        vel[vidx] * vel[vidx] +
                                        vel[vidx + 1] * vel[vidx + 1] +
                                        vel[vidx + 2] * vel[vidx + 2]);
                                    col = ColorMap(vmag, velMax);
                                }
                            }
                            tris.Add(i0); tris.Add(i1); tris.Add(i2);
                            colors.Add(col);
                        }

                        switch (inCount)
                        {
                            case 1:
                                if (cornerIn[a] == 1) Emit(va, vb, vc);
                                else if (cornerIn[b] == 1) Emit(va, ve, vd2);
                                else if (cornerIn[c] == 1) Emit(vb, vd2, vf);
                                else Emit(vc, vf, ve);
                                break;

                            case 3:
                                if (cornerIn[a] == 0) Emit(va, vc, vb);
                                else if (cornerIn[b] == 0) Emit(va, vd2, ve);
                                else if (cornerIn[c] == 0) Emit(vb, vf, vd2);
                                else Emit(vc, ve, vf);
                                break;

                            case 2:
                                // Группа 1: {vb, vc, vd2, ve} — in={a,b} или in={c,e}
                                if ((cornerIn[a] == 1 && cornerIn[b] == 1) ||
                                    (cornerIn[c] == 1 && cornerIn[e] == 1))
                                { Emit(vb, vc, ve); Emit(vb, ve, vd2); }
                                // Группа 2: {va, vc, vd2, vf} — in={a,c} или in={b,e}
                                else if ((cornerIn[a] == 1 && cornerIn[c] == 1) ||
                                         (cornerIn[b] == 1 && cornerIn[e] == 1))
                                { Emit(va, vc, vf); Emit(va, vf, vd2); }
                                // Группа 3: {va, vb, ve, vf} — in={a,e} или in={b,c}
                                else
                                { Emit(va, vb, vf); Emit(va, vf, ve); }
                                break;
                        }
                    }
                }

        var varr = verts.ToArray();
        var center = new Vector3((vw - 1) * 0.5f, (vh - 1) * 0.5f, (vd - 1) * 0.5f);
        float scale = 1f / Math.Max(1, Math.Max(vw - 1, Math.Max(vh - 1, vd - 1)));
        for (int i = 0; i < varr.Length; i++) varr[i] = (varr[i] - center) * scale;

        return new SurfaceMesh
        {
            Vertices = varr,
            Triangles = tris.ToArray(),
            TriangleColors = colors.ToArray()
        };
    }

    public static SurfaceMesh Smooth(SurfaceMesh mesh, int iterations, float lambda = 0.4f)
    {
        if (iterations <= 0 || mesh.Vertices.Length == 0) return mesh;
        int nv = mesh.Vertices.Length;
        int[] tris = mesh.Triangles;

        var adj = new HashSet<int>[nv];
        for (int t = 0; t < tris.Length; t += 3)
        {
            int a = tris[t], b = tris[t + 1], c = tris[t + 2];
            (adj[a] ??= new HashSet<int>()).Add(b); adj[a].Add(c);
            (adj[b] ??= new HashSet<int>()).Add(a); adj[b].Add(c);
            (adj[c] ??= new HashSet<int>()).Add(a); adj[c].Add(b);
        }

        var cur = mesh.Vertices.ToArray();
        var next = new Vector3[nv];
        for (int it = 0; it < iterations; it++)
        {
            for (int i = 0; i < nv; i++)
            {
                var nb = adj[i];
                if (nb == null || nb.Count == 0) { next[i] = cur[i]; continue; }
                var avg = Vector3.Zero;
                foreach (var j in nb) avg += cur[j];
                avg /= nb.Count;
                next[i] = Vector3.Lerp(cur[i], avg, lambda);
            }
            (cur, next) = (next, cur);
        }

        return new SurfaceMesh
        {
            Vertices = cur,
            Triangles = mesh.Triangles,
            TriangleColors = mesh.TriangleColors
        };
    }

    public static Color ColorMap(float v, float vmax)
    {
        float t = Math.Clamp(v / MathF.Max(vmax, 1e-10f), 0, 1);
        if (t < 0.25f) { float s = t / 0.25f; return Color.FromRgb(0, (byte)(255 * s), 255); }
        if (t < 0.50f) { float s = (t - 0.25f) / 0.25f; return Color.FromRgb(0, 255, (byte)(255 * (1 - s))); }
        if (t < 0.75f) { float s = (t - 0.50f) / 0.25f; return Color.FromRgb((byte)(255 * s), 255, 0); }
        { float s = (t - 0.75f) / 0.25f; return Color.FromRgb(255, (byte)(255 * (1 - s)), 0); }
    }
}