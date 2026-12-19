using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Simulation;

public sealed class LbmParameters
{
    public double Tau { get; init; } = 0.8;
    public float BodyForce { get; init; } = 1e-4f;
    public int MaxIterations { get; init; } = 30_000;
    public int CheckInterval { get; init; } = 200;
    public float ConvergenceTolerance { get; init; } = 1e-7f;
    public int ForceAxis { get; init; } = 0;
}

public sealed record VelocitySnapshot(int W, int H, int D, int Stride, float[] Data);

public sealed record LbmResult(
    double PermeabilityLBM, double PermeabilityM2, double PermeabilityDarcy,
    double MeanVelocity, int Iterations, bool Converged,
    VelocitySnapshot? Velocity, float MaxVelocity,
    long PoreVoxels, long MemoryUsedBytes);

public sealed record LbmProgress(int Iteration, int MaxIterations, float MeanVelocity, float Delta);

public static class LbmSolver
{
    private static readonly int[] Ex = { 0, 1, -1, 0, 0, 0, 0, 1, -1, 1, -1, 1, -1, 1, -1, 0, 0, 0, 0 };
    private static readonly int[] Ey = { 0, 0, 0, 1, -1, 0, 0, 1, 1, -1, -1, 0, 0, 0, 0, 1, -1, 1, -1 };
    private static readonly int[] Ez = { 0, 0, 0, 0, 0, 1, -1, 0, 0, 0, 0, 1, 1, -1, -1, 1, 1, -1, -1 };
    private static readonly float[] W = {
        1f/3f,
        1f/18f,1f/18f,1f/18f,1f/18f,1f/18f,1f/18f,
        1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f,1f/36f
    };
    private static readonly int[] Opp = { 0, 2, 1, 4, 3, 6, 5, 10, 9, 8, 7, 14, 13, 12, 11, 18, 17, 16, 15 };

    public static LbmResult Solve(Volume3D volume, LbmParameters p,
                                  IProgress<LbmProgress>? progress = null,
                                  CancellationToken ct = default)
    {
        int w = volume.Width, h = volume.Height, d = volume.Depth;
        long nL = (long)w * h * d;
        if (nL > int.MaxValue) throw new ArgumentException("Объём не помещается в int32 индексы.");

        var poreIndex = new int[nL];
        int poreCount = 0;
        for (int i = 0; i < (int)nL; i++)
            poreIndex[i] = volume.Data[i] == 0 ? poreCount++ : -1;

        if (poreCount == 0) throw new InvalidOperationException("Нет поровых вокселей (value == 0).");

        var pxs = new int[poreCount];
        var pys = new int[poreCount];
        var pzs = new int[poreCount];
        {
            int pi = 0;
            for (int z = 0; z < d; z++)
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (poreIndex[(z * h + y) * w + x] >= 0)
                        {
                            pxs[pi] = x; pys[pi] = y; pzs[pi] = z; pi++;
                        }
                    }
        }

        long fSize = (long)poreCount * 19;
        if (fSize > int.MaxValue) throw new InvalidOperationException(
            $"Слишком много поровых вокселей: {poreCount}. Примените субдискретизацию.");
        long memBytes = fSize * 4 * 2 + nL * 4;

        float[] f, fNew;
        try
        {
            f = new float[fSize];
            fNew = new float[fSize];
        }
        catch (OutOfMemoryException)
        {
            throw new InvalidOperationException(
                $"Недостаточно памяти: нужно ≈ {memBytes / (1024.0 * 1024 * 1024):0.##} GB. " +
                $"Примените «Субдискретизация ×2».");
        }

        for (int i = 0; i < poreCount; i++)
        {
            int b = i * 19;
            for (int k = 0; k < 19; k++) f[b + k] = W[k];
        }

        float fx = 0, fy = 0, fz = 0;
        if (p.ForceAxis == 0) fx = p.BodyForce;
        else if (p.ForceAxis == 1) fy = p.BodyForce;
        else fz = p.BodyForce;

        float tau = (float)p.Tau, invTau = 1f / tau;
        int whStride = w * h;

        float prevMeanUx = 0, lastMeanUx = 0;
        int iter = 0;
        bool converged = false;

        var opts = new ParallelOptions { CancellationToken = ct };

        while (iter < p.MaxIterations && !ct.IsCancellationRequested)
        {
            iter++;

            // Collision (BGK)
            Parallel.For(0, poreCount, opts, i =>
            {
                int b = i * 19;
                float rho = 0, ux = 0, uy = 0, uz = 0;
                for (int k = 0; k < 19; k++)
                {
                    float fk = f[b + k];
                    rho += fk; ux += fk * Ex[k]; uy += fk * Ey[k]; uz += fk * Ez[k];
                }
                if (rho <= 0) rho = 1e-6f;
                ux /= rho; uy /= rho; uz /= rho;

                float uxE = ux + 0.5f * fx / rho;
                float uyE = uy + 0.5f * fy / rho;
                float uzE = uz + 0.5f * fz / rho;
                float uSq = uxE * uxE + uyE * uyE + uzE * uzE;

                for (int k = 0; k < 19; k++)
                {
                    float eu = Ex[k] * uxE + Ey[k] * uyE + Ez[k] * uzE;
                    float feq = W[k] * rho * (1f + 3f * eu + 4.5f * eu * eu - 1.5f * uSq);
                    f[b + k] += (feq - f[b + k]) * invTau;
                }
            });

            // Streaming + bounce-back (с +=, потому что в одну ячейку могут прийти
            // частицы из streaming и bounce-back одновременно)
            Array.Clear(fNew);
            Parallel.For(0, poreCount, opts, i =>
            {
                int x = pxs[i], y = pys[i], z = pzs[i];
                int b = i * 19;
                for (int k = 0; k < 19; k++)
                {
                    int tx = x + Ex[k], ty = y + Ey[k], tz = z + Ez[k];
                    // Периодические границы
                    if (tx < 0) tx += w; else if (tx >= w) tx -= w;
                    if (ty < 0) ty += h; else if (ty >= h) ty -= h;
                    if (tz < 0) tz += d; else if (tz >= d) tz -= d;

                    int targetPore = poreIndex[(tz * h + ty) * w + tx];
                    float fval = f[b + k];
                    if (targetPore < 0)
                        fNew[b + Opp[k]] += fval;                 // bounce-back
                    else
                        fNew[targetPore * 19 + k] += fval;        // stream
                }
            });
            (f, fNew) = (fNew, f);

            if (iter % p.CheckInterval == 0)
            {
                float sumUx = 0;
                for (int i = 0; i < poreCount; i++)
                {
                    int b = i * 19;
                    float rho = 0, ux = 0;
                    for (int k = 0; k < 19; k++) { float fk = f[b + k]; rho += fk; ux += fk * Ex[k]; }
                    if (rho > 0) sumUx += ux / rho;
                }
                float meanUx = sumUx / poreCount;
                lastMeanUx = meanUx;
                float delta = Math.Abs(meanUx - prevMeanUx);
                progress?.Report(new LbmProgress(iter, p.MaxIterations, meanUx, delta));
                if (iter > p.CheckInterval * 5 && delta < p.ConvergenceTolerance) { converged = true; break; }
                prevMeanUx = meanUx;
            }
        }

        double nu = (p.Tau - 0.5) / 3.0;
        double meanU = Math.Abs(lastMeanUx);
        double kLBM = meanU * nu / p.BodyForce;
        double voxelM = volume.VoxelSizeMicrons * 1e-6;
        double kM2 = kLBM * voxelM * voxelM;
        double kDarcy = kM2 / 9.869233e-13;

        // Subsample velocity для визуализации
        int target = 64;
        int maxDim = Math.Max(w, Math.Max(h, d));
        int strideV = Math.Max(1, maxDim / target);
        int vw = Math.Max(1, w / strideV);
        int vh = Math.Max(1, h / strideV);
        int vd = Math.Max(1, d / strideV);
        var vel = new float[vw * vh * vd * 3];

        var sumVx = new float[vw * vh * vd];
        var sumVy = new float[vw * vh * vd];
        var sumVz = new float[vw * vh * vd];
        var cnts = new int[vw * vh * vd];

        for (int i = 0; i < poreCount; i++)
        {
            int b = i * 19;
            float rho = 0, ux = 0, uy = 0, uz = 0;
            for (int k = 0; k < 19; k++)
            {
                float fk = f[b + k];
                rho += fk; ux += fk * Ex[k]; uy += fk * Ey[k]; uz += fk * Ez[k];
            }
            if (rho <= 0) continue;
            ux /= rho; uy /= rho; uz /= rho;

            int bx = Math.Min(pxs[i] / strideV, vw - 1);
            int by = Math.Min(pys[i] / strideV, vh - 1);
            int bz = Math.Min(pzs[i] / strideV, vd - 1);
            int vi = (bz * vh + by) * vw + bx;
            sumVx[vi] += ux; sumVy[vi] += uy; sumVz[vi] += uz; cnts[vi]++;
        }
        float velMax = 0;
        for (int vi = 0; vi < vw * vh * vd; vi++)
        {
            if (cnts[vi] == 0) continue;
            float cx = sumVx[vi] / cnts[vi], cy = sumVy[vi] / cnts[vi], cz = sumVz[vi] / cnts[vi];
            vel[vi * 3] = cx; vel[vi * 3 + 1] = cy; vel[vi * 3 + 2] = cz;
            float mag = MathF.Sqrt(cx * cx + cy * cy + cz * cz);
            if (mag > velMax) velMax = mag;
        }

        return new LbmResult(
            kLBM, kM2, kDarcy, meanU, iter, converged,
            new VelocitySnapshot(vw, vh, vd, strideV, vel), velMax, poreCount, memBytes);
    }
}