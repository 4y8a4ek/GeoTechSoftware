using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using GeoTechSoftware.Core.Models;

namespace GeoTechSoftware.App.Rendering;

public static class SliceRenderer
{
    public static unsafe WriteableBitmap Render(Volume3D v, Axis axis, int index)
    {
        int w, h;
        switch (axis)
        {
            case Axis.Z: w = v.Width; h = v.Height; break;
            case Axis.Y: w = v.Width; h = v.Depth; break;
            default: w = v.Height; h = v.Depth; break;
        }
        index = Math.Clamp(index, 0, axis switch { Axis.Z => v.Depth - 1, Axis.Y => v.Height - 1, _ => v.Width - 1 });

        var bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96),
                                      PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var fb = bmp.Lock();
        var ptr = (byte*)fb.Address;
        for (int yy = 0; yy < h; yy++)
            for (int xx = 0; xx < w; xx++)
            {
                int srcIdx = axis switch
                {
                    Axis.Z => v.Index(xx, yy, index),
                    Axis.Y => v.Index(xx, index, yy),
                    _ => v.Index(index, xx, yy)
                };
                bool isPore = v.Data[srcIdx] == 0;
                byte r = isPore ? (byte)80 : (byte)45;
                byte g = isPore ? (byte)200 : (byte)35;
                byte b = isPore ? (byte)255 : (byte)28;
                int dst = (yy * w + xx) * 4;
                ptr[dst] = b; ptr[dst + 1] = g; ptr[dst + 2] = r; ptr[dst + 3] = 255;
            }
        return bmp;
    }
}