using SharpConsoleUI;
using SharpConsoleUI.Builders;
using SharpConsoleUI.Windows;
using cxshell.Shared;

namespace cxshell.Terminal;

public static class TerminalWindow
{
    public static Window CreateWindow(ConsoleWindowSystem windowSystem, string? workingDirectory = null)
    {
        var terminal = new TerminalBuilder()
            .WithExe("/bin/bash")
            .WithWorkingDirectory(workingDirectory ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))
            .Build();

        var (width, height) = WindowFit.Fit(windowSystem, 100, 30);
        var window = new WindowBuilder(windowSystem)
            .WithTitle("Terminal")
            .WithSize(width, height)
            .Centered()
            .AddControl(terminal)
            .OnClosed((sender, e) => terminal.Dispose())
            .Build();

        return window;
    }
}
