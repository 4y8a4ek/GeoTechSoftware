namespace GeoTechSoftware.Core.Models;

public sealed class Edge
{
    public int Id { get; init; }
    public int[] PointIds { get; init; } = new int[2];
}