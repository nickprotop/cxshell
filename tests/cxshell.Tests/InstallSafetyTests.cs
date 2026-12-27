using System.Net;
using System.Security.Cryptography;
using System.Text;
using cxshell.AppManager;
using cxshell.AppManager.Catalog;
using cxshell.Apps;

namespace cxshell.Tests;

public class InstallSafetyTests : IDisposable
{
    private const string Repo = "someone/app";
    private readonly string _dir = Directory.CreateTempSubdirectory("cxshell-test-").FullName;
    private readonly List<string> _log = new();

    public void Dispose() => Directory.Delete(_dir, true);

    private sealed class Log(List<string> lines) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress p) { lock (lines) lines.Add(p.Message); }
    }

    private static AppSource Source(string uri) => AppSource.TryParse(uri, out var s) ? s : throw new ArgumentException(uri);
    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Bytes(s))).ToLowerInvariant();

    private Task<InstallResult> InstallBinary(FakeGitHub hub) =>
        new BinaryInstaller(new HttpClient(hub)).InstallAsync(
            Source($"binary+github-release:{Repo}?asset=app-linux"), "app", _dir, new Log(_log), default);

    // --- checksums ---

    [Theory]
    [InlineData("  ")]
    [InlineData(" *")]
    [InlineData("")] // how some releases were published, with the hash and the name joined
    public async Task ADownloadThatMatchesItsChecksum_IsInstalled(string separator)
    {
        await InstallBinary(new FakeGitHub().Release(Repo, "v2",
            ("app-linux", Bytes("program")), ("SHA256SUMS", Bytes($"{Hash("other")}  other\n{Hash("program")}{separator}app-linux\n"))));

        Assert.Equal("program", File.ReadAllText(Path.Combine(_dir, "app")));
        Assert.Contains(_log, l => l.Contains("is correct"));
    }

    [Fact]
    public async Task ADownloadThatDoesNotMatch_IsRefused_AndTheOldProgramStays()
    {
        File.WriteAllText(Path.Combine(_dir, "app"), "old");

        await Assert.ThrowsAsync<InvalidOperationException>(() => InstallBinary(new FakeGitHub().Release(Repo, "v2",
            ("app-linux", Bytes("changed on the way")), ("SHA256SUMS", Bytes($"{Hash("program")}  app-linux\n")))));

        Assert.Equal("old", File.ReadAllText(Path.Combine(_dir, "app")));
    }

    [Fact]
    public async Task AReleaseWithoutChecksums_InstallsAndSaysSo()
    {
        await InstallBinary(new FakeGitHub().Release(Repo, "v2", ("app-linux", Bytes("program"))));

        Assert.True(File.Exists(Path.Combine(_dir, "app")));
        Assert.Contains(_log, l => l.Contains("not checked"));
    }

    [Fact]
    public async Task AnInstallScriptThatDoesNotMatch_IsNotRun()
    {
        var ran = Path.Combine(_dir, "ran");
        var hub = new FakeGitHub().Release(Repo, "v2",
            ("install.sh", Bytes($"touch '{ran}'\n")), ("SHA256SUMS", Bytes($"{Hash("the real script")}  install.sh\n")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => RunInstallScript(hub, default));

        Assert.False(File.Exists(ran));
    }

    // --- cancel ---

    private Task<InstallResult> RunInstallScript(FakeGitHub hub, CancellationToken ct) =>
        new ScriptInstaller(new HttpClient(hub)).InstallAsync(
            Source($"binary+github-release:{Repo}?installer=install.sh&exe=cxshell-test-app"), "cxshell-test-app", _dir, new Log(_log), ct);

    [Fact]
    public async Task Cancel_StopsTheScript_AndWhatItStarted()
    {
        if (OperatingSystem.IsWindows()) return;
        var started = Path.Combine(_dir, "started");
        var finished = Path.Combine(_dir, "finished");
        using var cts = new CancellationTokenSource();
        var install = RunInstallScript(new FakeGitHub().Release(Repo, "v2",
            ("install.sh", Bytes($"touch '{started}'\nsh -c \"sleep 2; touch '{finished}'\"\n"))), cts.Token);
        Assert.True(SpinWait.SpinUntil(() => File.Exists(started), TimeSpan.FromSeconds(10)));

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => install);
        await Task.Delay(3000);

        Assert.False(File.Exists(finished));
    }

    [Fact]
    public async Task ABashScript_RunsInBash()
    {
        if (!File.Exists("/bin/bash")) return;
        await RunInstallScript(new FakeGitHub().Release(Repo, "v2",
            ("install.sh", Bytes("#!/bin/bash\nif [[ abc == a* ]]; then echo bash-works; fi\n"))), default);

        Assert.Contains("bash-works", _log);
    }

    // --- the user's shell startup files ---

    private string Home(string bashrc)
    {
        Directory.CreateDirectory(Path.Combine(_dir, ".local", "bin"));
        File.WriteAllText(Path.Combine(_dir, ".bashrc"), bashrc);
        return _dir;
    }

    [Fact]
    public void LinesAnUninstallerRemoved_ArePutBack()
    {
        var before = $"export EDITOR=vim\nexport PATH=\"{_dir}/.local/bin:$PATH\"\nalias top={_dir}/.local/bin/cxtop\n";
        var files = ShellStartupFiles.Remember(Home(before));
        File.WriteAllText(Path.Combine(_dir, ".bashrc"), "export EDITOR=vim\n");

        Assert.Single(files.PutBack());
        Assert.Equal(before, File.ReadAllText(Path.Combine(_dir, ".bashrc")));
    }

    [Fact]
    public void AnyOtherChange_IsLeftAlone()
    {
        var files = ShellStartupFiles.Remember(Home($"export EDITOR=vim\nexport PATH=\"{_dir}/.local/bin:$PATH\"\n"));
        File.WriteAllText(Path.Combine(_dir, ".bashrc"), "export EDITOR=nano\n");

        Assert.Empty(files.PutBack());
        Assert.Equal("export EDITOR=nano\n", File.ReadAllText(Path.Combine(_dir, ".bashrc")));
    }

    [Fact]
    public void ALinkedStartupFile_IsALinkAgain()
    {
        if (OperatingSystem.IsWindows()) return;
        var real = Path.Combine(_dir, "dotfile");
        var link = Path.Combine(_dir, ".zshrc");
        var before = $"a=1\nexport PATH=\"{_dir}/.local/bin:$PATH\"\n";
        File.WriteAllText(real, before);
        File.CreateSymbolicLink(link, "dotfile");
        var files = ShellStartupFiles.Remember(_dir);
        File.Delete(link);
        File.WriteAllText(link, "a=1\n"); // what sed -i leaves

        Assert.Single(files.PutBack());
        Assert.Equal("dotfile", new FileInfo(link).LinkTarget);
        Assert.Equal(before, File.ReadAllText(real));
    }

    // --- updates ---

    [Theory]
    [InlineData("0.0.0+src.88ac995", true)]
    [InlineData("0.0.0+src.1234567", false)]
    [InlineData("0.0.0+src", false)]
    [InlineData("v1.0", false)]
    public void ASourceApp_IsUpToDate_WhenItWasBuiltFromTheNewestCommit(string installed, bool same)
    {
        var latest = SourceVersion.FromLsRemote(new[]
        {
            "warning: something git says",
            "1111111111111111111111111111111111111111\trefs/heads/other/main",
            "88ac995b7d3f4a0c9e2b6d8f1a3c5e7092b4d6f8\trefs/heads/main",
        }, "main");

        Assert.Equal(same, SourceVersion.IsSame(installed, latest!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.Forbidden)] // GitHub's limit for requests without an account
    public async Task WithoutANetwork_TheWholeCatalogIsStillShown(HttpStatusCode? answer)
    {
        var store = new ManifestStore("/nonexistent", _dir);
        var entry = new DesktopEntry { Id = "org.dotos.cxtop" };
        entry.Set("Name", "System Monitor");
        entry.Set("X-DotOS-Source", "binary+github-release:nickprotop/cxtop?asset=cxtop-linux-{arch}");
        entry.Set("X-DotOS-Version", "v0.0.1");
        entry.Save(store.UserManifestPath(entry.Id));
        var catalog = new EmbeddedCatalogProvider();
        var state = new AppStateService(catalog, store,
            new InstallManager(store, new IInstaller[] { new BinaryInstaller(new HttpClient(new NoNetwork(answer))) }));

        var apps = await state.WithUpdateChecksAsync(await state.GetAppsAsync());

        Assert.Equal((await catalog.GetCatalogAsync()).Count, apps.Count);
        var installed = Assert.Single(apps, a => a.Status == AppStatus.Installed);
        Assert.True(installed.UpdateCheckFailed);
    }

    [Fact]
    public async Task ASourceThatCannotBeReached_CountsAsNotChecked()
    {
        var store = new ManifestStore("/nonexistent", _dir);
        var entry = new DesktopEntry { Id = "org.dotos.cxtop" };
        entry.Set("X-DotOS-Source", $"source+git:{_dir}/no-repository?ref=main");
        entry.Set("X-DotOS-Version", "0.0.0+src.88ac995");
        entry.Save(store.UserManifestPath(entry.Id));
        var state = new AppStateService(new EmbeddedCatalogProvider(), store,
            new InstallManager(store, new IInstaller[] { new SourceInstaller(new NoneSandbox()) }));

        var apps = await state.WithUpdateChecksAsync(await state.GetAppsAsync());

        Assert.True(Assert.Single(apps, a => a.Status == AppStatus.Installed).UpdateCheckFailed);
    }

    // --- removing ---

    private async Task Remove(string script)
    {
        Home("a=1\n");
        File.WriteAllText(Path.Combine(_dir, ".local", "bin", "app"), "program");
        Directory.CreateDirectory(Path.Combine(_dir, ".config", "app"));
        await new ScriptInstaller(new HttpClient(new FakeGitHub().Release(Repo, "v2", ("uninstall.sh", Bytes(script)))), _dir)
            .RemoveAsync(Source($"binary+github-release:{Repo}?installer=install.sh&uninstaller=uninstall.sh&exe=app"),
                "app", new Log(_log), default).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.False(File.Exists(Path.Combine(_dir, ".local", "bin", "app")));
        Assert.True(Directory.Exists(Path.Combine(_dir, ".config", "app")));
    }

    [Fact]
    public async Task AnUninstallerThatAsksOnTheTerminal_NeitherWaitsNorLeavesTheProgram()
    {
        if (!File.Exists("/usr/bin/script")) return;
        // What ServerHub published up to 0.0.49 does.
        await Remove("""
            #!/bin/bash
            read -p "Continue? [y/N] " -n 1 -r < /dev/tty
            if [[ ! $REPLY =~ ^[Yy]$ ]]; then echo cancelled; exit 0; fi
            rm "$HOME/.local/bin/app"; rm -rf "$HOME/.config/app"
            """);
        Assert.Contains(_log, l => l.Contains("known paths"));
    }

    [Fact]
    public async Task AnUninstallerIsToldNotToAsk()
    {
        if (!File.Exists("/usr/bin/script")) return;
        await Remove("#!/bin/bash\n[ \"$1\" = --yes ] && rm \"$HOME/.local/bin/app\"\n");
        Assert.DoesNotContain(_log, l => l.Contains("known paths"));
    }
}
