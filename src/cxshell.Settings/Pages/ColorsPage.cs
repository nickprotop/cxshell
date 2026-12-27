using SharpConsoleUI;
using SharpConsoleUI.Builders;
using SharpConsoleUI.Controls;
using cxshell.Shared;

namespace cxshell.Settings.Pages;

public static class ColorsPage
{
    private static readonly (string Label, string Value)[] Accents =
    {
        ("Theme default", Accent.ThemeDefault),
        ("Blue", "blue"), ("Green", "green"), ("Orange", "orange"),
        ("Pink", "pink"), ("Purple", "purple"),
    };

    public static void Build(ScrollablePanelControl panel, ConsoleWindowSystem ws)
    {
        panel.AddControl(Controls.Markup()
            .AddLine("[bold rgb(120,180,255)]Colors[/]")
            .AddEmptyLine()
            .Build());

        panel.AddControl(Controls.RuleBuilder()
            .WithTitle("Accent")
            .WithColor(new Color(60, 100, 160))
            .Build());

        var saved = SettingsStore.GetString(ws, Accent.SettingKey, Accent.ThemeDefault);
        var selIndex = Math.Max(0, Array.FindIndex(Accents, a => a.Value == saved));

        var dd = Controls.Dropdown("Accent color");
        foreach (var (label, value) in Accents) dd.AddItem(label, value);
        panel.AddControl(dd
            .SelectedIndex(selIndex)
            .OnSelectedValueChanged((_, value) =>
            {
                if (value == null) return;
                SettingsStore.SetString(ws, Accent.SettingKey, value);
                Accent.Apply(ws);
            })
            .WithMargin(0, 1, 0, 1)
            .Build());

        panel.AddControl(Controls.Markup()
            .AddLine("[dim]Colors the active window, focused buttons and selected items.[/]")
            .AddLine("[dim]It stays when you change the theme.[/]")
            .Build());
    }
}
