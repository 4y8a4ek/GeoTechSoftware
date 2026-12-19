using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.Core.IO;

public static class RawVolumeReader
{
    public static Volume3D Read(string path, int? cubeSize = null, int bytesPerVoxel = 1,
                                double voxelSizeMicrons = 5.0)
    {
        var fi = new FileInfo(path);
        long len = fi.Length;

        int n = cubeSize ?? (int)Math.Round(Math.Cbrt((double)len / bytesPerVoxel));

        long expected = (long)n * n * n * bytesPerVoxel;
        if (expected != len)
            throw new InvalidDataException(
                $"Ожидалось {expected} байт для куба {n}^3 × {bytesPerVoxel} б/вокс, в файле {len}.");

        var raw = new byte[len];
        using (var fs = File.OpenRead(path))
        {
            int read = 0;
            while (read < raw.Length)
            {
                int r = fs.Read(raw, read, raw.Length - read);
                if (r == 0) throw new EndOfStreamException();
                read += r;
            }
        }

        byte[] data;
        if (bytesPerVoxel == 1) data = raw;
        else if (bytesPerVoxel == 2)
        {
            data = new byte[(long)n * n * n];
            for (long i = 0; i < data.LongLength; i++) data[i] = raw[i * 2 + 1];
        }
        else throw new NotSupportedException($"bytesPerVoxel={bytesPerVoxel}");

        return new Volume3D(n, n, n, data, voxelSizeMicrons, fi.Name);
    }
}