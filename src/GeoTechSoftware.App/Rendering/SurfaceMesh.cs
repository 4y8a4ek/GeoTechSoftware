using System.Numerics;
using Avalonia.Media;

namespace GeoTechSoftware.App.Rendering;

public sealed class SurfaceMesh
{
    public required Vector3[] Vertices { get; init; }
    public required int[] Triangles { get; init; }
    public required Color[] TriangleColors { get; init; }

    public int TriangleCount => Triangles.Length / 3;
}