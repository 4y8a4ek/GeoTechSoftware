using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Analysis;

public sealed record PorosityResult(double Porosity, long PoreVoxels, long TotalVoxels);

public static class PorosityCalculator
{
    /// <summary>Поры определены как value == 0 (порог сегментации = 1).</summary>
    public static PorosityResult Compute(Volume3D v)
    {
        long pores = 0;
        var d = v.Data;
        for (int i = 0; i < d.Length; i++) if (d[i] == 0) pores++;
        return new PorosityResult((double)pores / d.Length, pores, d.Length);
    }
}