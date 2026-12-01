using System.Runtime.InteropServices;
using HalconDotNet;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Vision;

public static class HalconImageConverter
{
    public static HObject ToHObject(ImageFrame frame)
    {
        HalconRuntimeBootstrapper.EnsureLoaded();
        var mono = frame.PixelFormat == PixelFormatKind.Mono8 ? CopyMono(frame) : BgrToMono(frame);
        var handle = GCHandle.Alloc(mono, GCHandleType.Pinned);
        try
        {
            HOperatorSet.GenImage1(out HObject image, "byte", frame.Width, frame.Height, handle.AddrOfPinnedObject());
            return image;
        }
        finally { handle.Free(); }
    }

    public static ImageFrame FromFile(string path)
    {
        HalconRuntimeBootstrapper.EnsureLoaded();
        if (!File.Exists(path)) throw new FileNotFoundException("找不到离线图像文件。", path);
        HOperatorSet.ReadImage(out HObject source, path);
        using (source)
        {
            HOperatorSet.CountChannels(source, out HTuple channels);
            HObject gray;
            if (channels.I == 1) HOperatorSet.CopyImage(source, out gray);
            else HOperatorSet.Rgb1ToGray(source, out gray);
            using (gray)
            {
                HOperatorSet.GetImagePointer1(gray, out HTuple pointer, out _, out HTuple width, out HTuple height);
                var data = new byte[checked(width.I * height.I)];
                Marshal.Copy(pointer.IP, data, 0, data.Length);
                return new ImageFrame
                {
                    Width = width.I,
                    Height = height.I,
                    Stride = width.I,
                    PixelFormat = PixelFormatKind.Mono8,
                    Data = data,
                    CapturedAt = DateTimeOffset.Now,
                    Sequence = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                };
            }
        }
    }

    private static byte[] CopyMono(ImageFrame frame)
    {
        if (frame.Stride == frame.Width) return (byte[])frame.Data.Clone();
        var result = new byte[checked(frame.Width * frame.Height)];
        for (var y = 0; y < frame.Height; y++) Buffer.BlockCopy(frame.Data, y * frame.Stride, result, y * frame.Width, frame.Width);
        return result;
    }
    private static byte[] BgrToMono(ImageFrame frame)
    {
        var result = new byte[checked(frame.Width * frame.Height)];
        for (var y = 0; y < frame.Height; y++) for (var x = 0; x < frame.Width; x++)
        {
            var source = y * frame.Stride + x * 3;
            result[y * frame.Width + x] = (byte)((frame.Data[source] * 29 + frame.Data[source + 1] * 150 + frame.Data[source + 2] * 77) >> 8);
        }
        return result;
    }
}
