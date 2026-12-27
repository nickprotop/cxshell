using SharpConsoleUI;
using SharpConsoleUI.Builders;
using SharpConsoleUI.Controls;
using cxshell.Shared;

namespace cxshell.Settings.Pages;

/// <summary>
/// Tray indicator toggles (clock / network / battery), persisted to the registry. DesktopShell
/// reads these at startup (falling back to CxShellConfig defaults) and on <see cref="Changed"/>. Keys live under
/// <c>cxshell/Settings</c> as <c>tray.showClock|showNetwork|showBattery</c>.
/// </summary>
public static class TrayPage
{
    /// <summary>Raised on the UI thread after a tray setting was saved.</summary>
    public static event Action? Changed;

    private static void Save(ConsoleWindowSystem ws, string key, bool value)
    {
        SettingsStore.SetBool(ws, key, value);
        Changed?.Invoke();
    }

    public static void Build(ScrollablePanelControl panel, ConsoleWindowSystem ws)
    {
        panel.AddControl(Controls.Markup()
            .AddLine("[bold rgb(252,152,103)]Tray[/]")
            .AddEmptyLine()
            .Build());

        panel.AddControl(Controls.RuleBuilder()
            .WithTitle("Indicators")
            .WithColor(new Color(60, 100, 160))
            .Build());

        panel.AddControl(Controls.Checkbox("Show clock")
            .Checked(SettingsStore.GetBool(ws, "tray.showClock", true))
            .OnCheckedChanged((_, v) => Save(ws, "tray.showClock", v))
            .WithMargin(0, 1, 0, 0)
            .Build());

        panel.AddControl(Controls.Checkbox("Show network status")
            .Checked(SettingsStore.GetBool(ws, "tray.showNetwork", true))
            .OnCheckedChanged((_, v) => Save(ws, "tray.showNetwork", v))
            .WithMargin(0, 1, 0, 0)
            .Build());

        panel.AddControl(Controls.Checkbox("Show battery status")
            .Checked(SettingsStore.GetBool(ws, "tray.showBattery", true))
            .OnCheckedChanged((_, v) => Save(ws, "tray.showBattery", v))
            .WithMargin(0, 1, 0, 0)
            .Build());
    }
}
