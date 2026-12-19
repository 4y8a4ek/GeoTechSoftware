namespace GeoTechSoftware.Core.Simulation;

/// <summary>Разреженная матрица в формате CSR.</summary>
public sealed class CsrMatrix
{
    public int[] RowPtr { get; }
    public int[] ColIdx { get; }
    public double[] Values { get; }
    public int Rows => RowPtr.Length - 1;
    public int Cols { get; }

    public CsrMatrix(int[] rowPtr, int[] colIdx, double[] values, int cols)
    {
        RowPtr = rowPtr;
        ColIdx = colIdx;
        Values = values;
        Cols = cols;
    }

    public void Multiply(double[] x, double[] y)
    {
        for (int i = 0; i < Rows; i++)
        {
            double sum = 0;
            int start = RowPtr[i];
            int end = RowPtr[i + 1];
            for (int p = start; p < end; p++)
                sum += Values[p] * x[ColIdx[p]];
            y[i] = sum;
        }
    }
}