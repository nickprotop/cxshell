using System.Diagnostics;

namespace cxshell.Apps;

/// <summary>
/// Installs a binary app by running the publisher's release install script (e.g. install.sh)
/// instead of downloading a single asset. The script is NOT sandboxed — callers MUST obtain
/// user consent first (Application Standard §5). Used for multi-asset apps like ServerHub
/// (binary + widgets). Removal (added separately) runs the publisher uninstall script under a
/// pty, with best-effort known-path deletion as a fallback.
/// </summary>
public sealed class ScriptInstaller : IInstaller
{
    private readonly HttpClient _http;
    private readonly string _home;

    public ScriptInstaller(HttpClient http, string? home = null)
    {
        _http = http;
        _home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public bool CanHandle(AppSource s) =>
        s.Kind == SourceKind.Binary && s.Scheme == "github-release" && s.Installer != null;

    public async Task<InstallResult> InstallAsync(AppSource source, string idLeaf, string installRoot,
        IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var installerAsset = source.Installer
            ?? throw new InvalidOperationException("ScriptInstaller requires an 'installer' param");
        var exe = source.Exe ?? idLeaf;

        var (scriptPath, tag) = await DownloadScriptAsync(source, installerAsset, progress, ct);
        try { await RunScriptAsync(scriptPath, uninstall: false, progress, ct); }
        finally { TryDeleteFile(scriptPath); }

        var home = _home;
        var execPath = Path.Combine(home, ".local", "bin", exe);
        progress.Report(new($"Installed via {installerAsset} ({tag})", 1.0));
        return new InstallResult(execPath, tag);
    }

    public async Task<string?> QueryLatestVersionAsync(AppSource source, CancellationToken ct)
    {
        var tag = await GitHubLatestTagAsync(source, ct);
        return tag;
    }

    /// <summary>Remove a script-installed app: run the publisher uninstaller without questions. When
    /// it fails, or ends without removing the program, delete the known paths it targets.</summary>
    public async Task RemoveAsync(AppSource source, string idLeaf,
        IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var home = _home;
        var exe = source.Exe ?? idLeaf;
        if (source.Uninstaller is { } asset)
        {
            try
            {
                var (scriptPath, _) = await DownloadScriptAsync(source, asset, progress, ct);
                var startupFiles = ShellStartupFiles.Remember(home);
                try { await RunScriptAsync(scriptPath, uninstall: true, progress, ct); }
                finally
                {
                    foreach (var file in startupFiles.PutBack())
                        progress.Report(new($"Put back the lines the uninstaller removed from {file}"));
                    TryDeleteFile(scriptPath);
                }
                // An uninstaller that asks and gets no answer cancels, and can still report success.
                if (!File.Exists(Path.Combine(home, ".local", "bin", exe))) return;
                progress.Report(new("The uninstaller left the program in place; removing known paths"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                progress.Report(new($"uninstaller failed ({ex.Message}); removing known paths"));
            }
        }
        KnownPathRemove(home, exe, idLeaf);
        progress.Report(new("Removed.", 1.0));
    }

    /// <summary>Delete the paths a publisher uninstaller targets: binary, its -uninstall helper,
    /// and the app's share dir. Config (~/.config/&lt;idLeaf&gt;) is left in place by default.
    /// Publishers name the helper both ways — ServerHub drops <c>&lt;exe&gt;-uninstall</c> while
    /// lazycaddy/cxnet/cxgpu/cxagent drop <c>&lt;exe&gt;-uninstall.sh</c> — so remove both.</summary>
    public static void KnownPathRemove(string home, string exe, string idLeaf)
    {
        var bin = Path.Combine(home, ".local", "bin");
        TryDeleteFile(Path.Combine(bin, exe));
        TryDeleteFile(Path.Combine(bin, $"{exe}-uninstall"));
        TryDeleteFile(Path.Combine(bin, $"{exe}-uninstall.sh"));
        TryDeleteDir(Path.Combine(home, ".local", "share", idLeaf));
    }

    private static void TryDeleteFile(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
    private static void TryDeleteDir(string p) { try { if (Directory.Exists(p)) Directory.Delete(p, true); } catch { } }

    // --- helpers ---

    private async Task<(string path, string tag)> DownloadScriptAsync(
        AppSource source, string asset, IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var tag = await GitHubLatestTagAsync(source, ct);
        var url = $"https://github.com/{source.Locator}/releases/download/{tag}/{asset}";
        progress.Report(new($"Downloading {asset} ({tag})…"));
        var tmp = Path.Combine(Path.GetTempPath(), $"dotos-{Guid.NewGuid():N}-{asset}");
        var bytes = await _http.GetByteArrayAsync(url, ct);
        await File.WriteAllBytesAsync(tmp, bytes, ct);
        try
        {
            ReleaseChecksums.Check(await DownloadSumsAsync(source, tag, ct), asset, tmp, progress);
        }
        catch
        {
            TryDeleteFile(tmp);
            throw;
        }
        Chmod755(tmp);
        return (tmp, tag);
    }

    /// <summary>The release's checksum file, or null when it has none.</summary>
    private async Task<string?> DownloadSumsAsync(AppSource source, string tag, CancellationToken ct)
    {
        var url = $"https://github.com/{source.Locator}/releases/download/{tag}/{ReleaseChecksums.FileName}";
        using var resp = await _http.GetAsync(url, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    private async Task<string> GitHubLatestTagAsync(AppSource source, CancellationToken ct)
    {
        var api = $"https://api.github.com/repos/{source.Locator}/releases/latest";
        using var req = new HttpRequestMessage(HttpMethod.Get, api);
        req.Headers.UserAgent.ParseAdd("DotOS-AppManager");
        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = System.Text.Json.JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("tag_name").GetString() ?? "0";
    }

    private static void Chmod755(string path)
    {
        using var p = Process.Start(new ProcessStartInfo("chmod", $"755 \"{path}\"") { UseShellExecute = false });
        p?.WaitForExit();
    }

    /// <summary>bash when the script asks for it: sh does not understand its <c>[[ ]]</c> tests.</summary>
    private static string ShellFor(string scriptPath)
    {
        var first = File.ReadLines(scriptPath).FirstOrDefault() ?? "";
        return first.StartsWith("#!", StringComparison.Ordinal) && first.Contains("bash") && File.Exists("/bin/bash")
            ? "/bin/bash"
            : "/bin/sh";
    }

    /// <summary>
    /// Run a downloaded script. An uninstaller gets <c>--yes</c> and a terminal of its own with nobody
    /// at it: one that still asks would otherwise read the keys typed into cxshell, and wait for ever.
    /// </summary>
    private async Task RunScriptAsync(string scriptPath, bool uninstall,
        IProgress<InstallProgress> progress, CancellationToken ct)
    {
        var exe = uninstall ? "/usr/bin/script" : ShellFor(scriptPath);
        string[] args = uninstall
            ? ["-qec", $"{ShellFor(scriptPath)} '{scriptPath}' --yes", "/dev/null"]
            : [scriptPath];

        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardInput = uninstall,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.Environment["HOME"] = _home;

        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"failed to start {exe}");
        p.OutputDataReceived += (_, e) => { if (e.Data != null) progress.Report(new(e.Data)); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) progress.Report(new(e.Data)); };
        if (uninstall) p.StandardInput.Close();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await ProcessRunner.WaitOrKillAsync(p, ct);
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"script exited with code {p.ExitCode}");
    }
}
