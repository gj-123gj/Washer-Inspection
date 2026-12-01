using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Persistence;

public sealed class BmpImageArchive(string rootDirectory) : IImageArchive
{
    private readonly string _root = Path.GetFullPath(rootDirectory);
    public async Task<string> SaveAsync(ImageFrame frame, int productNumber, InspectionVerdict verdict, CancellationToken cancellationToken = default)
    {
        var dayDirectory = Path.Combine(_root, DateTime.Now.ToString("yyyyMMdd")); Directory.CreateDirectory(dayDirectory);
        var path = Path.Combine(dayDirectory, $"{productNumber}_{DateTime.Now:HHmmss_fff}_{verdict}.bmp");
        await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 81920, true);
        var rowBytes = ((frame.Width * 3 + 3) / 4) * 4; var pixelBytes = rowBytes * frame.Height; var offset = 54; var length = offset + pixelBytes;
        var header = new byte[offset]; header[0] = (byte)'B'; header[1] = (byte)'M';
        WriteInt(header, 2, length); WriteInt(header, 10, offset); WriteInt(header, 14, 40); WriteInt(header, 18, frame.Width); WriteInt(header, 22, frame.Height);
        header[26] = 1; header[28] = 24; WriteInt(header, 34, pixelBytes);
        await stream.WriteAsync(header, cancellationToken);
        var row = new byte[rowBytes];
        for (var y = frame.Height - 1; y >= 0; y--)
        {
            Array.Clear(row);
            for (var x = 0; x < frame.Width; x++)
            {
                if (frame.PixelFormat == PixelFormatKind.Mono8) { var value = frame.Data[y * frame.Stride + x]; row[x * 3] = value; row[x * 3 + 1] = value; row[x * 3 + 2] = value; }
                else Buffer.BlockCopy(frame.Data, y * frame.Stride + x * 3, row, x * 3, 3);
            }
            await stream.WriteAsync(row, cancellationToken);
        }
        return path;
    }
    private static void WriteInt(byte[] data, int offset, int value) => BitConverter.GetBytes(value).CopyTo(data, offset);
}
