using System.Numerics;

namespace GeoTechSoftware.Core.Models;

public sealed class TetrahedronElement
{
    public int Id { get; init; }
    public int[] PointIds { get; init; } = new int[4];
    public int[] EdgeIds { get; init; } = new int[6];
    public int[] FaceIds { get; init; } = new int[4];
    public int[] NeighborIds { get; init; } = { -1, -1, -1, -1 };

    public double Volume { get; set; }
    public Vector3[] Gradients { get; } = new Vector3[4];
}