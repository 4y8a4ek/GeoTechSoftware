using System.Numerics;

namespace GeoTechSoftware.Core.Analysis;

public sealed class VoxelMesh
{
    public required Vector3[] Nodes { get; init; }
    public required (int X, int Y, int Z)[] Indices { get; init; }
    public float VoxelSize { get; init; } = 0.01f;

    public int NodeCount => Nodes.Length;

    public static readonly VoxelMesh Empty = new()
    {
        Nodes = Array.Empty<Vector3>(),
        Indices = Array.Empty<(int, int, int)>(),
        VoxelSize = 0.01f
    };
}