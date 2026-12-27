namespace cxshell.FileManager;

public static class FileOperations
{
    private const int TextProbeBytes = 8192;

    public static string GetFileIcon(string extension) => extension.ToLowerInvariant() switch
    {
        ".cs" => "[green]#[/]",
        ".csproj" or ".sln" or ".slnx" => "[blue]P[/]",
        ".json" => "[yellow]{}[/]",
        ".xml" => "[cyan]<>[/]",
        ".md" or ".txt" => "[white]T[/]",
        ".yml" or ".yaml" => "[magenta]Y[/]",
        ".html" or ".htm" => "[red]H[/]",
        ".css" => "[blue]S[/]",
        ".js" or ".ts" => "[yellow]J[/]",
        ".py" => "[blue]Py[/]",
        ".sh" or ".bash" => "[green]$[/]",
        ".png" or ".jpg" or ".gif" or ".svg" => "[magenta]I[/]",
        ".zip" or ".tar" or ".gz" => "[red]Z[/]",
        ".dll" or ".exe" => "[dim]B[/]",
        ".log" => "[dim]L[/]",
        _ => "[dim].[/]"
    };

    public static string FormatFileSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):F1} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):F1} GB"
    };

    private static bool IsLink(string path) => new FileInfo(path).LinkTarget != null;

    /// <summary>True for anything at that path, a link whose target is gone included.</summary>
    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path) || IsLink(path);

    /// <summary>Delete a file or a folder with its content. Of a link only the link is deleted.</summary>
    public static void DeleteFile(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: !IsLink(path));
        else if (Exists(path))
            File.Delete(path);
    }

    public static void RenameFile(string oldPath, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName) || newName is "." or ".."
            || newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("That is not a valid name.");

        Move(oldPath, Path.Combine(Path.GetDirectoryName(oldPath)!, newName));
    }

    /// <summary>Move without ever replacing something that is already there.</summary>
    public static void Move(string source, string destination)
    {
        if (source == destination) return;
        if (Exists(destination))
            throw new IOException($"\"{Path.GetFileName(destination)}\" already exists there.");
        if (Directory.Exists(source) && !IsLink(source))
        {
            RefuseIntoItself(source, destination);
            Directory.Move(source, destination);
        }
        else
            File.Move(source, destination);
    }

    /// <summary>
    /// Copy a file or a folder into <paramref name="folder"/>, under a free name when it is taken.
    /// A copy that fails or is cancelled leaves nothing behind.
    /// </summary>
    /// <returns>The path of the copy.</returns>
    public static string CopyInto(string source, string folder, CancellationToken ct = default)
    {
        var destination = FreeName(folder, Path.GetFileName(source));
        if (Directory.Exists(source) && !IsLink(source)) RefuseIntoItself(source, destination);
        try
        {
            Copy(source, destination, ct);
            return destination;
        }
        catch
        {
            try { DeleteFile(destination); } catch { }
            throw;
        }
    }

    private static void Copy(string source, string destination, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (new FileInfo(source).LinkTarget is { } target)
        {
            // The link itself, so a link that points back up does not copy forever.
            File.CreateSymbolicLink(destination, target);
        }
        else if (Directory.Exists(source))
        {
            Directory.CreateDirectory(destination);
            foreach (var entry in Directory.GetFileSystemEntries(source))
                Copy(entry, Path.Combine(destination, Path.GetFileName(entry)), ct);
        }
        else
            File.Copy(source, destination);
    }

    private static void RefuseIntoItself(string source, string destination)
    {
        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source)) + Path.DirectorySeparatorChar;
        if (Path.GetFullPath(destination).StartsWith(parent, StringComparison.Ordinal))
            throw new IOException("A folder cannot go into itself.");
    }

    private static string FreeName(string folder, string name)
    {
        var path = Path.Combine(folder, name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        if (stem.Length == 0) (stem, extension) = (name, ""); // .bashrc has no extension
        for (var i = 2; Exists(path); i++)
            path = Path.Combine(folder, $"{stem} ({i}){extension}");
        return path;
    }

    /// <summary>The existing folder meant by <paramref name="answer"/>, seen from <paramref name="from"/>.</summary>
    public static string ResolveFolder(string from, string answer)
    {
        if (answer == "~" || answer.StartsWith("~/", StringComparison.Ordinal))
            answer = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + answer[1..];
        var folder = Path.GetFullPath(answer, from);
        return Directory.Exists(folder) ? folder : throw new IOException($"There is no folder {folder}");
    }

    /// <summary>False when the start of the file holds a zero byte, as programs and images do.</summary>
    public static bool LooksLikeText(string path)
    {
        using var file = File.OpenRead(path);
        var buffer = new byte[TextProbeBytes];
        var read = file.Read(buffer, 0, buffer.Length);
        return Array.IndexOf(buffer, (byte)0, 0, read) < 0;
    }

    /// <summary>The user's editor and its arguments, or null when there is none.</summary>
    public static (string Exe, string[] Args)? FindEditor()
    {
        var choices = new[]
        {
            Environment.GetEnvironmentVariable("VISUAL"), Environment.GetEnvironmentVariable("EDITOR"),
            "nano", "vim", "vi",
        };
        foreach (var choice in choices)
        {
            var parts = (choice ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 0 && FindProgram(parts[0]) is { } exe)
                return (exe, parts[1..]);
        }
        return null;
    }

    private static string? FindProgram(string name)
    {
        if (Path.IsPathRooted(name)) return File.Exists(name) ? name : null;
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name))
            .FirstOrDefault(File.Exists);
    }

    public static bool HasSubdirectories(string path)
    {
        try
        {
            return Directory.EnumerateDirectories(path).Any(d => !Path.GetFileName(d).StartsWith('.'));
        }
        catch
        {
            return false;
        }
    }
}
