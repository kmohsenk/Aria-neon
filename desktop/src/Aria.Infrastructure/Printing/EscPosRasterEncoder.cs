using System.Net.Sockets;
using SkiaSharp;

namespace Aria.Infrastructure.Printing;

public static class EscPosRasterEncoder
{
    private static readonly byte[] InitCmd = [0x1B, 0x40];
    private static readonly byte[] FeedAndCutCmd = [0x1B, 0x64, 0x04, 0x1D, 0x56, 0x42, 0x00];
    private static readonly byte[] OpenDrawerCmd = [0x1B, 0x70, 0x00, 0x19, 0xFA];

    public static byte[] RenderLinesToEscPos(IReadOnlyList<string> lines, int paperWidthMm = 80, bool openCashDrawer = false)
    {
        var widthPx = paperWidthMm <= 58 ? 384 : 576;
        var lineHeight = paperWidthMm <= 58 ? 28 : 34;
        var heightPx = Math.Max(64, (lines.Count + 2) * lineHeight);

        using var bitmap = new SKBitmap(widthPx, heightPx, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);

        using var paint = new SKPaint
        {
            Color = SKColors.Black,
            IsAntialias = true,
            TextSize = paperWidthMm <= 58 ? 18 : 22,
            TextAlign = SKTextAlign.Right,
            Typeface = SKTypeface.FromFamilyName("Vazirmatn") ?? SKTypeface.Default
        };

        var y = lineHeight;
        foreach (var line in lines)
        {
            canvas.DrawText(line ?? string.Empty, widthPx - 12, y, paint);
            y += lineHeight;
        }

        return EncodeBitmapToEscPos(bitmap, openCashDrawer);
    }

    public static byte[] EncodeBitmapToEscPos(SKBitmap bitmap, bool openCashDrawer = false)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;
        var widthBytes = (width + 7) / 8;

        using var ms = new MemoryStream();
        ms.Write(InitCmd);
        if (openCashDrawer)
            ms.Write(OpenDrawerCmd);

        // GS v 0 m xL xH yL yH d1...dk
        ms.WriteByte(0x1D);
        ms.WriteByte(0x76);
        ms.WriteByte(0x30);
        ms.WriteByte(0x00);
        ms.WriteByte((byte)(widthBytes & 0xFF));
        ms.WriteByte((byte)((widthBytes >> 8) & 0xFF));
        ms.WriteByte((byte)(height & 0xFF));
        ms.WriteByte((byte)((height >> 8) & 0xFF));

        for (var y = 0; y < height; y++)
        {
            for (var xByte = 0; xByte < widthBytes; xByte++)
            {
                byte slice = 0;
                for (var bit = 0; bit < 8; bit++)
                {
                    var x = xByte * 8 + bit;
                    if (x >= width) continue;
                    var pixel = bitmap.GetPixel(x, y);
                    var lum = (pixel.Red * 299 + pixel.Green * 587 + pixel.Blue * 114) / 1000;
                    if (lum < 128)
                        slice |= (byte)(0x80 >> bit);
                }
                ms.WriteByte(slice);
            }
        }

        ms.Write(FeedAndCutCmd);
        return ms.ToArray();
    }

    public static async Task SendRawTcpAsync(string ipAddress, int port, byte[] data, CancellationToken ct)
    {
        using var client = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));
        await client.ConnectAsync(ipAddress, port, cts.Token);
        await using var stream = client.GetStream();
        await stream.WriteAsync(data, cts.Token);
        await stream.FlushAsync(cts.Token);
    }
}
