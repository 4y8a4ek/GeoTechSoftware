using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Simulation;

public sealed record FemDarcyResult(
    double PermeabilityLattice,
    double PermeabilityM2,
    double PermeabilityDarcy,
    double TotalFlux,
    int NodeCount,
    int TetCount,
    int Iterations,
    bool Converged,
    double ResidualNorm);

public static class FemDarcySolver
{
    public static FemDarcyResult Solve(
        Volume3D volume,
        int stride,
        double permeabilityLattice = 1.0,
        CancellationToken ct = default)
    {
        stride = Math.Max(1, stride);

        long approxTets = (long)(volume.Width / stride) * (volume.Height / stride) * (volume.Depth / stride) * 5;
        if (approxTets > 2_000_000)
            throw new InvalidOperationException(
                $"Слишком много тетраэдров (~{approxTets:N0}). Увеличьте stride (текущий {stride}).");

        var mesh = VoxelTetrahedralizer.Build(volume, showSolid: false, stride: stride);
        int n = mesh.Nodes.Length;
        if (n == 0 || mesh.TetrahedronCount == 0)
            throw new InvalidOperationException("Нет поровых тетраэдров. Проверьте объём.");

        double xmin = mesh.Nodes.Min(p => p.X);
        double xmax = mesh.Nodes.Max(p => p.X);
        double tol = 1e-5;

        var isFixed = new bool[n];
        var prescribed = new double[n];
        var onInlet = new bool[n];
        var onOutlet = new bool[n];

        for (int i = 0; i < n; i++)
        {
            double x = mesh.Nodes[i].X;
            if (Math.Abs(x - xmin) < tol) { isFixed[i] = true; prescribed[i] = 1.0; onInlet[i] = true; }
            else if (Math.Abs(x - xmax) < tol) { isFixed[i] = true; prescribed[i] = 0.0; onOutlet[i] = true; }
        }

        if (!onInlet.Any() || !onOutlet.Any())
            throw new InvalidOperationException(
                "Не найдены узлы на входе/выходе. Возможно, поровое пространство не связано по оси X.");

        var adjacency = new HashSet<int>[n];
        for (int i = 0; i < n; i++) adjacency[i] = new HashSet<int>();

        foreach (var elem in mesh.Elements)
        {
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    if (i != j) adjacency[elem.PointIds[i]].Add(elem.PointIds[j]);
        }

        var rowPtr = new int[n + 1];
        for (int i = 0; i < n; i++) rowPtr[i + 1] = rowPtr[i] + adjacency[i].Count + 1;
        int nnz = rowPtr[n];
        var colIdx = new int[nnz];
        var values = new double[nnz];

        int pos = 0;
        for (int i = 0; i < n; i++)
        {
            colIdx[pos++] = i;
            foreach (var j in adjacency[i]) colIdx[pos++] = j;
        }

        foreach (var elem in mesh.Elements)
        {
            double vol = elem.Volume;
            if (vol < 1e-15) continue;

            var K = new double[4, 4];
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 4; j++)
                    K[i, j] = permeabilityLattice * vol *
                              Vector3.Dot(elem.Gradients[i], elem.Gradients[j]);

            for (int i = 0; i < 4; i++)
            {
                int gi = elem.PointIds[i];
                for (int j = 0; j < 4; j++)
                {
                    int gj = elem.PointIds[j];
                    AddToRow(rowPtr, colIdx, values, gi, gj, K[i, j]);
                }
            }
        }

        var b = new double[n];
        var modifiedValues = (double[])values.Clone();
        var modifiedB = (double[])b.Clone();

        for (int i = 0; i < n; i++)
        {
            if (!isFixed[i]) continue;
            for (int p = rowPtr[i]; p < rowPtr[i + 1]; p++)
                modifiedValues[p] = (colIdx[p] == i) ? 1.0 : 0.0;
            modifiedB[i] = prescribed[i];
        }

        for (int i = 0; i < n; i++)
        {
            if (isFixed[i]) continue;
            for (int p = rowPtr[i]; p < rowPtr[i + 1]; p++)
            {
                int j = colIdx[p];
                if (isFixed[j] && j != i)
                {
                    modifiedB[i] -= values[p] * prescribed[j];
                    modifiedValues[p] = 0.0;
                }
            }
        }

        var A = new CsrMatrix(rowPtr, colIdx, modifiedValues, n);
        var cg = CgSolver.Solve(A, modifiedB, tol: 1e-10, maxIter: 20000);
        var p_field = cg.Solution;

        double totalFlux = 0;
        int elems = mesh.Elements.Count;
        for (int t = 0; t < elems; t++)
        {
            var elem = mesh.Elements[t];
            for (int f = 0; f < 4; f++)
            {
                int[] faceLocal = GetFaceLocalIndices(f);
                int a = elem.PointIds[faceLocal[0]];
                int bb = elem.PointIds[faceLocal[1]];
                int c = elem.PointIds[faceLocal[2]];

                if (onInlet[a] && onInlet[bb] && onInlet[c])
                {
                    var pa = mesh.Nodes[a];
                    var pb = mesh.Nodes[bb];
                    var pc = mesh.Nodes[c];
                    float area = 0.5f * Vector3.Cross(pb - pa, pc - pa).Length();

                    var gradP = Vector3.Zero;
                    for (int k = 0; k < 4; k++)
                        gradP += (float)p_field[elem.PointIds[k]] * elem.Gradients[k];

                    totalFlux += -permeabilityLattice * gradP.X * area;
                }
            }
        }

        double L = xmax - xmin;
        double ySpan = mesh.Nodes.Max(p => p.Y) - mesh.Nodes.Min(p => p.Y);
        double zSpan = mesh.Nodes.Max(p => p.Z) - mesh.Nodes.Min(p => p.Z);
        double areaTotal = ySpan * zSpan;
        double dP = 1.0;

        double kLattice = Math.Abs(totalFlux) * L / (areaTotal * dP);

        double voxelM = volume.VoxelSizeMicrons * 1e-6;
        double kM2 = kLattice * voxelM * voxelM;
        double kDarcy = kM2 / 9.869233e-13;

        return new FemDarcyResult(
            kLattice, kM2, kDarcy, totalFlux,
            n, mesh.TetrahedronCount,
            cg.Iterations, cg.Converged, cg.ResidualNorm);
    }

    private static int[] GetFaceLocalIndices(int f) => f switch
    {
        0 => new[] { 0, 1, 2 },
        1 => new[] { 0, 1, 3 },
        2 => new[] { 0, 2, 3 },
        3 => new[] { 1, 2, 3 },
        _ => throw new ArgumentOutOfRangeException()
    };

    private static void AddToRow(int[] rowPtr, int[] colIdx, double[] values, int row, int col, double val)
    {
        for (int p = rowPtr[row]; p < rowPtr[row + 1]; p++)
        {
            if (colIdx[p] == col) { values[p] += val; return; }
        }
        throw new InvalidOperationException($"Entry ({row}, {col}) not in sparsity pattern.");
    }
}