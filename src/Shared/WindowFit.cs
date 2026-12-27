using SharpConsoleUI;

namespace cxshell.Shared;

/// <summary>
/// Limits a window's preferred size to the desktop, so on a small terminal (80x24 over SSH) its
/// right and bottom edges, with the buttons and the status line, stay on screen.
/// </summary>
internal static class WindowFit
{
    public static (int Width, int Height) Fit(ConsoleWindowSystem ws, int width, int height)
    {
        var desktop = ws.DesktopDimensions;
        return (Math.Min(width, Math.Max(1, desktop.Width)), Math.Min(height, Math.Max(1, desktop.Height)));
    }
}
