using System;

namespace GeoTechSoftware.Core.Simulation;

public static class CgSolver
{
    public sealed record Result(double[] Solution, int Iterations, bool Converged, double ResidualNorm);

    public static Result Solve(CsrMatrix A, double[] b, double tol = 1e-10, int maxIter = 20000)
    {
        int n = A.Rows;
        var x = new double[n];
        var r = new double[n];
        var p = new double[n];
        var Ap = new double[n];

        Array.Copy(b, r, n);
        Array.Copy(b, p, n);

        double rr = Dot(r, r);
        double bNorm = Math.Sqrt(rr);
        if (bNorm < 1e-30)
            return new Result(x, 0, true, 0);

        int it;
        for (it = 0; it < maxIter; it++)
        {
            A.Multiply(p, Ap);
            double pAp = Dot(p, Ap);
            if (Math.Abs(pAp) < 1e-30) break;

            double alpha = rr / pAp;
            for (int i = 0; i < n; i++)
            {
                x[i] += alpha * p[i];
                r[i] -= alpha * Ap[i];
            }

            double rrNew = Dot(r, r);
            if (Math.Sqrt(rrNew) / bNorm < tol)
                return new Result(x, it + 1, true, Math.Sqrt(rrNew));

            double beta = rrNew / rr;
            for (int i = 0; i < n; i++)
                p[i] = r[i] + beta * p[i];
            rr = rrNew;
        }

        return new Result(x, it, false, Math.Sqrt(rr));
    }

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}