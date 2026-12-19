using System.Numerics;

namespace GeoTechSoftware.Core.Models;

public sealed class Point
{
    public int Id { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public Vector3 AsVector3 => new((float)X, (float)Y, (float)Z);
}