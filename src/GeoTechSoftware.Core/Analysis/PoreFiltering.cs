using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.Analysis;

public static class PoreFiltering
{
    public sealed record FilterResult(Volume3D Volume, long LargestComponentVoxels, int ComponentsTotal, long RemovedVoxels);

    public static FilterResult KeepLargest(Volume3D vol)
    {
        var (labels, sizes) = Label(vol);
        if (sizes.Length <= 1) return new FilterResult(vol, 0, 0, 0);

        int best = 0; long bestSize = 0;
        for (int l = 1; l < sizes.Length; l++)
            if (sizes[l] > bestSize) { bestSize = sizes[l]; best = l; }

        var data = new byte[vol.Data.Length];
        Array.Fill(data, (byte)255);
        long removed = 0;
        for (int i = 0; i < vol.Data.Length; i++)
        {
            if (labels[i] == best) data[i] = 0;
            else if (vol.Data[i] == 0) removed++;
        }

        var filtered = new Volume3D(vol.Width, vol.Height, vol.Depth, data,
                                    vol.VoxelSizeMicrons, vol.Name + " · main cluster");
        return new FilterResult(filtered, bestSize, sizes.Length - 1, removed);
    }

    private static (int[] labels, long[] sizes) Label(Volume3D vol)
    {
        int w = vol.Width, h = vol.Height, d = vol.Depth;
        int n = w * h * d;
        int wh = w * h;
        var labels = new int[n];
        for (int i = 0; i < n; i++) labels[i] = vol.Data[i] == 0 ? 0 : -1;

        var sizes = new List<long> { 0 };
        var stack = new Stack<int>();
        int current = 0;

        for (int start = 0; start < n; start++)
        {
            if (labels[start] != 0) continue;
            current++;
            long count = 0;
            stack.Push(start);
            labels[start] = current;

            void Visit(int ni)
            {
                if (labels[ni] == 0) { labels[ni] = current; stack.Push(ni); }
            }

            while (stack.Count > 0)
            {
                int i = stack.Pop();
                count++;
                int x = i % w;
                int y = (i / w) % h;

                if (x > 0) Visit(i - 1);
                if (x < w - 1) Visit(i + 1);
                if (y > 0) Visit(i - w);
                if (y < h - 1) Visit(i + w);
                if (i >= wh) Visit(i - wh);
                if (i < n - wh) Visit(i + wh);
            }
            sizes.Add(count);
        }
        return (labels, sizes.ToArray());
    }
}