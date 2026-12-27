using SharpConsoleUI;
using SharpConsoleUI.Builders;
using SharpConsoleUI.Controls;
using SharpConsoleUI.Core;
using SharpConsoleUI.Dialogs;
using SharpConsoleUI.Flows;
using SharpConsoleUI.Layout;
using SharpConsoleUI.Parsing;
using cxshell.Shared;

namespace cxshell.FileManager;

/// <summary>The Files window: a folder tree, the content of the current folder and its actions.</summary>
public sealed class FileManagerWindow
{
    private const int WindowWidth = 90;
    private const int WindowHeight = 30;
    private const int EditorWidth = 100;
    private const int EditorHeight = 30;
    private const int TreeColumnWidth = 35;

    /// <summary>More than this is not listed, and the window says how many are left out.</summary>
    public const int MaxEntries = 5000;

    private const string LazyPlaceholder = "[dim]Loading...[/]";
    private const string DateFormat = "yyyy-MM-dd HH:mm";
    private const string KeyHints =
        "[bold]Enter[/][dim] open  [/][bold]F2[/][dim] rename  [/][bold]F5[/][dim] copy  [/]" +
        "[bold]F6[/][dim] move  [/][bold]F7[/][dim] new folder  [/][bold]Del[/][dim] delete[/]";

    private readonly ConsoleWindowSystem _ws;
    private readonly MarkupControl _pathBar;
    private readonly TreeControl _tree;
    private readonly TableControl _table;
    private readonly MarkupControl _statusBar;
    private readonly Window _window;
    private string _currentDir;

    public static Window CreateWindow(ConsoleWindowSystem windowSystem, string? startPath = null)
    {
        var startDir = startPath ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!Directory.Exists(startDir))
            startDir = Directory.GetCurrentDirectory();
        return new FileManagerWindow(windowSystem, startDir)._window;
    }

    private FileManagerWindow(ConsoleWindowSystem windowSystem, string startDir)
    {
        _ws = windowSystem;
        _currentDir = startDir;
        var (width, height) = WindowFit.Fit(windowSystem, WindowWidth, WindowHeight);

        _pathBar = Controls.Markup(" ")
            .StickyTop()
            .WithName("pathBar")
            .Build();

        _tree = BuildDirectoryTree(startDir);

        var scrollPanel = Controls.ScrollablePanel()
            .AddControl(_tree)
            .WithVerticalAlignment(VerticalAlignment.Fill)
            .Build();

        _table = Controls.Table()
            .AddColumn("Name")
            .AddColumn("Size", TextJustification.Right, 10)
            .AddColumn("Modified", TextJustification.Right, 18)
            .NoBorder()
            .WithHeaderColors(Color.White, Color.DarkSlateGray1)
            .StretchHorizontal()
            .WithVerticalAlignment(VerticalAlignment.Fill)
            .WithName("fileTable")
            .Build();

        _statusBar = Controls.Markup(" ")
            .StickyBottom()
            .WithName("statusBar")
            .Build();

        _tree.SelectedNodeChanged += (_, args) =>
        {
            if (args.Node?.Tag is string path && Directory.Exists(path))
                ShowDirectory(path);
        };

        _tree.NodeExpandCollapse += (_, args) =>
        {
            if (args.Node is { IsExpanded: true, Tag: string path })
                LoadChildDirectories(args.Node, path);
        };

        _table.RowActivated += (_, rowIndex) =>
        {
            if (rowIndex >= 0 && rowIndex < _table.RowCount && _table.Rows[rowIndex].Tag is string path)
                Open(path);
        };

        var grid = Controls.HorizontalGrid()
            .Column(col => col.Width(Math.Min(TreeColumnWidth, width / 3)).Add(scrollPanel))
            .Column(col => col.Flex().Add(_table))
            .WithSplitterAfter(0)
            .WithVerticalAlignment(VerticalAlignment.Fill)
            .Build();

        _window = new WindowBuilder(windowSystem)
            .WithTitle("File Manager")
            .WithSize(width, height)
            .Centered()
            .AddControls(_pathBar, grid, _statusBar)
            .OnKeyPressed(OnKey)
            .Build();

        ShowDirectory(startDir);
    }

    private void OnKey(object? sender, KeyPressedEventArgs e)
    {
        switch (e.KeyInfo.Key)
        {
            case ConsoleKey.Escape:
                _ws.CloseWindow(_window);
                break;
            case ConsoleKey.Backspace:
                if (Path.GetDirectoryName(_currentDir) is { } parent && Directory.Exists(parent))
                    ShowDirectory(parent);
                break;
            case ConsoleKey.F2: _ = RenameAsync(); break;
            case ConsoleKey.F5: _ = CopyAsync(); break;
            case ConsoleKey.F6: _ = MoveAsync(); break;
            case ConsoleKey.F7: _ = NewFolderAsync(); break;
            case ConsoleKey.Delete: _ = DeleteAsync(); break;
            default: return;
        }
        e.Handled = true;
    }

    // --- Actions -------------------------------------------------------------------------------

    private string? SelectedPath => _table.SelectedRow?.Tag as string;

    private void Open(string path)
    {
        if (Directory.Exists(path))
        {
            ShowDirectory(path);
            return;
        }

        try
        {
            if (!FileOperations.LooksLikeText(path))
                Notify("This is not a text file, so it cannot be opened here.", NotificationSeverity.Warning);
            else if (FileOperations.FindEditor() is not { } editor)
                Notify("No editor found. Set EDITOR to the one you use.", NotificationSeverity.Warning);
            else if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
                OpenEditor(editor.Exe, editor.Args, path);
            else
                Notify("Opening files is not supported on this system.", NotificationSeverity.Warning);
        }
        catch (Exception ex)
        {
            Notify(ex.Message, NotificationSeverity.Danger);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void OpenEditor(string exe, string[] args, string path)
    {
        var terminal = new TerminalBuilder()
            .WithExe(exe)
            .WithArgs([.. args, path])
            .WithWorkingDirectory(Path.GetDirectoryName(path)!)
            .Build();
        var (width, height) = WindowFit.Fit(_ws, EditorWidth, EditorHeight);
        var window = new WindowBuilder(_ws)
            .WithTitle(Path.GetFileName(path))
            .WithSize(width, height)
            .Centered()
            .AddControl(terminal)
            .OnClosed((_, _) =>
            {
                terminal.Dispose();
                Reload(); // the size and date may have changed
            })
            .Build();
        _ws.AddWindow(window);
        _ws.SetActiveWindow(window);
    }

    private Task RenameAsync() => RunAsync(async path =>
    {
        var name = await Dialogs.PromptAsync(_ws, "Rename", "New name:", Path.GetFileName(path), parent: _window);
        if (name == null || name == Path.GetFileName(path)) return;
        FileOperations.RenameFile(path, name);
        _ws.EnqueueOnUIThread(() => Reload(Path.Combine(Path.GetDirectoryName(path)!, name)));
    });

    private Task CopyAsync() => RunAsync(async path =>
    {
        if (await AskFolderAsync("Copy") is not { } folder) return;
        await WorkAsync("Copying", path, ct => FileOperations.CopyInto(path, folder, ct));
    });

    private Task MoveAsync() => RunAsync(async path =>
    {
        if (await AskFolderAsync("Move") is not { } folder) return;
        await WorkAsync("Moving", path, _ => FileOperations.Move(path, Path.Combine(folder, Path.GetFileName(path))));
    });

    /// <summary>Ask where to copy or move to: a path, relative to the current folder, or from ~.</summary>
    private async Task<string?> AskFolderAsync(string action)
    {
        var from = _currentDir;
        var answer = await Dialogs.PromptAsync(_ws, action, $"{action} to this folder:",
            Path.TrimEndingDirectorySeparator(from) + Path.DirectorySeparatorChar, parent: _window);
        return string.IsNullOrWhiteSpace(answer) ? null : FileOperations.ResolveFolder(from, answer.Trim());
    }

    private Task DeleteAsync() => RunAsync(async path =>
    {
        var what = Directory.Exists(path) ? "the folder and everything in it" : "the file";
        // Cancel comes first because the first button is the one Enter presses.
        var answer = await Dialogs.ShowAsync(_ws, "Delete",
            $"Delete {what}?\n{Path.GetFileName(path)}\nIt cannot be brought back.",
            new FlowButton[] { new("Cancel", FlowVerdict.Cancel), new("Delete", FlowVerdict.Yes) },
            NotificationSeverityEnum.Warning, _window, literal: true);
        if (answer != FlowVerdict.Yes) return;
        await WorkAsync("Deleting", path, _ => FileOperations.DeleteFile(path));
    });

    private async Task NewFolderAsync()
    {
        var parent = _currentDir;
        try
        {
            var name = await Dialogs.PromptAsync(_ws, "New folder", "Name:", parent: _window);
            if (string.IsNullOrWhiteSpace(name)) return;
            if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new IOException("That is not a valid name.");
            var path = Path.Combine(parent, name);
            if (FileOperations.Exists(path))
                throw new IOException($"\"{name}\" already exists.");
            Directory.CreateDirectory(path);
            _ws.EnqueueOnUIThread(() => Reload(path));
        }
        catch (Exception ex)
        {
            ReportError(ex);
        }
    }

    /// <summary>Run an action on the selected entry and show what went wrong, if anything did.</summary>
    private async Task RunAsync(Func<string, Task> action)
    {
        if (SelectedPath is not { } path) return;
        try
        {
            await action(path);
        }
        catch (Exception ex)
        {
            ReportError(ex);
        }
    }

    /// <summary>Do slow file work off the UI thread, behind a progress window that can cancel it.</summary>
    private async Task WorkAsync(string title, string path, Action<CancellationToken> work)
    {
        Exception? error = null;
        await Dialogs.RunWithProgressAsync(_ws, title, Path.GetFileName(path), async (ct, _) =>
        {
            try
            {
                await Task.Run(() => work(ct), ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            return true;
        }, parent: _window);
        _ws.EnqueueOnUIThread(() => Reload());
        if (error != null) ReportError(error);
    }

    private void ReportError(Exception ex) =>
        _ws.EnqueueOnUIThread(() => Notify(ex.Message, NotificationSeverity.Danger));

    private void Notify(string message, NotificationSeverity severity) =>
        _ws.NotificationStateService.ShowNotification("Files", MarkupParser.Escape(message), severity);

    // --- Content -------------------------------------------------------------------------------

    /// <summary>A name as it is: brackets are not markup, and a line break cannot split the row.</summary>
    private static string Display(string name) =>
        MarkupParser.Escape(string.Concat(name.Select(c => char.IsControl(c) ? '?' : c)));

    private void ShowDirectory(string path, string? select = null)
    {
        _currentDir = path;
        _pathBar.SetContent(new List<string> { $"[bold] {Display(path)}[/]" });
        var count = PopulateFileTable(path, select);
        _statusBar.SetContent(new List<string> { $"[dim]{count} item{(count == 1 ? "" : "s")}   [/]{KeyHints}" });
    }

    /// <summary>Read the current folder again, here and in the tree.</summary>
    private void Reload(string? select = null)
    {
        if (!Directory.Exists(_currentDir))
        {
            var parent = Path.GetDirectoryName(_currentDir);
            while (parent != null && !Directory.Exists(parent)) parent = Path.GetDirectoryName(parent);
            if (parent == null) return;
            _currentDir = parent;
            select = null;
        }
        if (FindNode(_tree.RootNodes, _currentDir) is { } node)
        {
            node.ClearChildren();
            AddLazyChildren(node, _currentDir);
        }
        ShowDirectory(_currentDir, select ?? SelectedPath);
    }

    private static TreeNode? FindNode(IEnumerable<TreeNode> nodes, string path)
    {
        foreach (var node in nodes)
        {
            if (node.Tag as string == path) return node;
            if (FindNode(node.Children, path) is { } found) return found;
        }
        return null;
    }

    private static TreeControl BuildDirectoryTree(string rootPath)
    {
        var builder = Controls.Tree()
            .WithGuide(TreeGuide.Line)
            .WithName("dirTree")
            .WithVerticalAlignment(VerticalAlignment.Fill);

        var rootName = Path.GetFileName(rootPath);
        if (string.IsNullOrEmpty(rootName))
            rootName = rootPath;

        var rootNode = builder.AddRootNode($"[cyan]{Display(rootName)}[/]");
        rootNode.Tag = rootPath;
        rootNode.IsExpanded = true;

        AddLazyChildren(rootNode, rootPath);

        return builder.Build();
    }

    private static void AddLazyChildren(TreeNode parentNode, string dirPath)
    {
        try
        {
            // Hidden folders are taken out first, so they never use up the places of the others.
            var dirs = Directory.GetDirectories(dirPath)
                .Where(d => !Path.GetFileName(d).StartsWith('.'))
                .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                .ToList();

            foreach (var dir in dirs.Take(MaxEntries))
            {
                var node = parentNode.AddChild($"[cyan]{Display(Path.GetFileName(dir))}[/]");
                node.Tag = dir;
                node.IsExpanded = false;

                if (FileOperations.HasSubdirectories(dir))
                    node.AddChild(LazyPlaceholder);
            }
            if (dirs.Count > MaxEntries)
                parentNode.AddChild($"[yellow]{dirs.Count - MaxEntries} more[/]");
        }
        catch
        {
            parentNode.AddChild("[red]Access denied[/]");
        }
    }

    private static void LoadChildDirectories(TreeNode parentNode, string dirPath)
    {
        if (parentNode.Children.Count > 0 &&
            !(parentNode.Children.Count == 1 && parentNode.Children[0].Text == LazyPlaceholder))
            return;

        parentNode.ClearChildren();
        AddLazyChildren(parentNode, dirPath);
    }

    /// <summary>Fill the table. Returns how many entries the folder has, listed or not.</summary>
    private int PopulateFileTable(string dirPath, string? select)
    {
        _table.ClearRows();
        List<string> entries;
        try
        {
            entries = Sorted(Directory.GetDirectories(dirPath))
                .Concat(Sorted(Directory.GetFiles(dirPath)))
                .ToList();
        }
        catch
        {
            _table.AddRow("[red]Access denied[/]", "", "");
            return 0;
        }

        foreach (var entry in entries.Take(MaxEntries))
            _table.AddRow(ToRow(entry));

        if (entries.Count == 0)
            _table.AddRow("[dim](empty directory)[/]", "", "");
        else if (entries.Count > MaxEntries)
            _table.AddRow($"[yellow]{entries.Count - MaxEntries} more, not listed[/]", "", "");

        var index = select == null ? -1 : entries.IndexOf(select);
        _table.SelectedRowIndex = index >= 0 && index < MaxEntries ? index : 0;
        return entries.Count;
    }

    private static IEnumerable<string> Sorted(string[] paths) =>
        paths.OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);

    private static TableRow ToRow(string path)
    {
        var name = Display(Path.GetFileName(path));
        // One entry that cannot be read must not hide the others.
        string date = "?", size = "?";
        var isDirectory = Directory.Exists(path);
        try
        {
            date = File.GetLastWriteTime(path).ToString(DateFormat);
            if (!isDirectory) size = FileOperations.FormatFileSize(new FileInfo(path).Length);
        }
        catch { }

        return isDirectory
            ? new TableRow($"[cyan]{name}/[/]", "[dim]DIR[/]", $"[dim]{date}[/]") { Tag = path }
            : new TableRow($"{FileOperations.GetFileIcon(Path.GetExtension(path))} {name}", size, $"[dim]{date}[/]") { Tag = path };
    }
}
