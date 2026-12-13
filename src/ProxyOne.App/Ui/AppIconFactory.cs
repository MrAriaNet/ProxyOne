using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ProxyOne.App.Ui;

internal static class AppIconFactory
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon Create()
    {
        using var bitmap = new Bitmap(64, 64, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using (var brush = new SolidBrush(UiTheme.HeaderBg))
            {
                g.FillEllipse(brush, 2, 2, 60, 60);
            }

            using (var brush = new SolidBrush(UiTheme.Accent))
            {
                g.FillEllipse(brush, 14, 14, 36, 36);
            }

            using var pen = new Pen(Color.White, 3.5f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round
            };
            g.DrawArc(pen, 22, 22, 20, 20, 210, 120);
            g.DrawArc(pen, 18, 18, 28, 28, 210, 120);
            g.FillEllipse(Brushes.White, 30, 30, 4, 4);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }
}
