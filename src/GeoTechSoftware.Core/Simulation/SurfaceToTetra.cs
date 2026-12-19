using System.Collections.Generic;
using System.Numerics;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Simulation;

public static class SurfaceToTetra
{
    public static TetrahedralMesh Convert(
        Vector3[] surfaceVertices,
        int[] surfaceTriangles,
        float inwardOffset = 0.001f)
    {
        var nodes = new List<Vector3>(surfaceVertices.Length + surfaceTriangles.Length / 3);
        var tets = new List<int>(surfaceTriangles.Length * 4 / 3);

        nodes.AddRange(surfaceVertices);

        for (int i = 0; i < surfaceTriangles.Length; i += 3)
        {
            int a = surfaceTriangles[i];
            int b = surfaceTriangles[i + 1];
            int c = surfaceTriangles[i + 2];

            var pa = surfaceVertices[a];
            var pb = surfaceVertices[b];
            var pc = surfaceVertices[c];

            var center = (pa + pb + pc) / 3f;
            var normal = Vector3.Normalize(Vector3.Cross(pb - pa, pc - pa));
            var inner = center - normal * inwardOffset;

            int innerIdx = nodes.Count;
            nodes.Add(inner);

            tets.Add(a); tets.Add(b); tets.Add(c); tets.Add(innerIdx);
        }

        var mesh = new TetrahedralMesh
        {
            Nodes = nodes.ToArray(),
            Tetrahedra = tets.ToArray(),
            OriginalSurfaceVertexCount = surfaceVertices.Length
        };
        mesh.BuildTopology();
        mesh.ComputeGeometry();
        return mesh;
    }
}