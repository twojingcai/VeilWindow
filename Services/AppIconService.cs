using System.Reflection;
using System.Runtime.InteropServices;

namespace VeilWindow.Services;

/// <summary>
/// Loads the application icon embedded in the assembly. Keeps a single visual
/// identity across the exe, tray, settings window and About dialog.
/// </summary>
public static class AppIconService
{
    private const string ResourceName = "VeilWindow.app.ico";

    public static Icon Load()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is not null)
            {
                var icon = new Icon(stream);
                // Clone so the returned icon does not depend on the stream lifetime.
                return (Icon)icon.Clone();
            }
        }
        catch
        {
            // Fall through to the generated fallback icon.
        }
        return CreateFallback();
    }

    /// <summary>Extracts a specific size from the ICO; useful for the tray.</summary>
    public static Icon LoadSize(int width, int height)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is not null)
            {
                using var full = new Icon(stream);
                var sized = new Icon(full, width, height);
                return (Icon)sized.Clone();
            }
        }
        catch
        {
            // Fall through.
        }
        return CreateFallback();
    }

    private static Icon CreateFallback()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Color.FromArgb(37, 99, 235));
            g.FillEllipse(brush, 2, 2, 28, 28);
            using var eye = new Pen(Color.White, 2F);
            g.DrawEllipse(eye, 7, 11, 18, 10);
            g.FillEllipse(Brushes.White, 14, 14, 4, 4);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
