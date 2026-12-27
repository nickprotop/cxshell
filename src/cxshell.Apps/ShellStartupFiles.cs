namespace cxshell.Apps;

/// <summary>
/// Puts back lines that an app's uninstaller took out of <c>.bashrc</c> or <c>.zshrc</c>.
/// </summary>
/// <remarks>
/// Uninstallers published before December 2026 delete every line that mentions <c>~/.local/bin</c>:
/// the PATH entry that cxshell and the other installed apps need, and the user's own lines with it.
/// Only that exact change is undone. A file that changed in any other way is left as it is.
/// </remarks>
public sealed class ShellStartupFiles
{
    private static readonly string[] Names = { ".bashrc", ".zshrc" };

    private sealed record Saved(string Path, string? LinkTarget, string Text);

    private readonly string _binDir;
    private readonly List<Saved> _saved = new();

    private ShellStartupFiles(string home)
    {
        _binDir = Path.Combine(home, ".local", "bin");
        foreach (var name in Names)
        {
            var path = Path.Combine(home, name);
            try
            {
                if (File.Exists(path))
                    _saved.Add(new(path, new FileInfo(path).LinkTarget, File.ReadAllText(path)));
            }
            catch { /* unreadable: nothing to put back */ }
        }
    }

    public static ShellStartupFiles Remember(string home) => new(home);

    /// <summary>Undo the removal. Returns the files that were put back.</summary>
    public IReadOnlyList<string> PutBack()
    {
        var restored = new List<string>();
        foreach (var file in _saved)
        {
            try
            {
                if (!File.Exists(file.Path)) continue;
                var now = File.ReadAllText(file.Path);
                if (now == file.Text || !IsOnlyThatRemoval(file.Text, now)) continue;

                // sed -i replaces a symlink with a plain file; the file it pointed to is unchanged.
                if (file.LinkTarget != null && new FileInfo(file.Path).LinkTarget == null)
                {
                    File.Delete(file.Path);
                    File.CreateSymbolicLink(file.Path, file.LinkTarget);
                }
                File.WriteAllText(file.Path, file.Text);
                restored.Add(file.Path);
            }
            catch { /* best effort */ }
        }
        return restored;
    }

    private bool IsOnlyThatRemoval(string before, string after) =>
        Lines(before).Where(l => !l.Contains(_binDir, StringComparison.Ordinal)).SequenceEqual(Lines(after));

    private static string[] Lines(string text) => text.TrimEnd('\n').Split('\n').Where(l => l.Length > 0).ToArray();
}
