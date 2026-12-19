namespace GeoTechSoftware.Core.Models;

public sealed class Face
{
    public int Id { get; init; }
    public int[] PointIds { get; init; } = new int[3];
    public int[] EdgeIds { get; init; } = new int[3];
    public int LeftTetId { get; set; } = -1;
    public int RightTetId { get; set; } = -1;

    public bool IsBoundary => (LeftTetId == -1) || (RightTetId == -1);
}