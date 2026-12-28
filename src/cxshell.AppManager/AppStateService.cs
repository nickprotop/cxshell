using cxshell.AppManager.Catalog;
using cxshell.Apps;

namespace cxshell.AppManager;

public enum AppStatus { Available, Installed, UpdateAvailable }

/// <summary>A catalog entry joined with its installed state.</summary>
public sealed record AppView(CatalogEntry Entry, AppStatus Status, string? InstalledVersion,
    bool UpdateCheckFailed = false)
{
    /// <summary>
    /// The installed version to show. A release records its tag, which already starts with a "v", and a build from
    /// source records a commit, which has no use for one.
    /// </summary>
    public string VersionText => InstalledVersion switch
    {
        null or "" => "?",
        [>= '0' and <= '9', ..] version when version.Contains('.') => "v" + version,
        var version => version
    };
}

/// <summary>
/// Joins the catalog with installed manifests to compute each app's status. Update detection is
/// best-effort/async (queries release tags / git refs) and refreshed on demand.
/// </summary>
public sealed class AppStateService
{
    private readonly ICatalogProvider _catalog;
    private readonly ManifestStore _store;
    private readonly InstallManager _installer;

    public AppStateService(ICatalogProvider catalog, ManifestStore store, InstallManager installer)
    {
        _catalog = catalog;
        _store = store;
        _installer = installer;
    }

    public async Task<IReadOnlyList<AppView>> GetAppsAsync(CancellationToken ct = default)
    {
        var catalog = await _catalog.GetCatalogAsync(ct);
        var installed = _store.EnumerateAll();

        var views = new List<AppView>();
        foreach (var entry in catalog)
        {
            if (installed.TryGetValue(entry.Id, out var manifest))
                views.Add(new AppView(entry, AppStatus.Installed, manifest.Version));
            else
                views.Add(new AppView(entry, AppStatus.Available, null));
        }
        return views.OrderBy(v => v.Entry.Order).ThenBy(v => v.Entry.Name).ToList();
    }

    /// <summary>How long one update check may take before it counts as failed.</summary>
    private static readonly TimeSpan UpdateCheckTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Check installed apps for updates. A check that fails, because the machine is offline or GitHub
    /// refuses more requests, marks that app and never hides the list.
    /// </summary>
    public async Task<IReadOnlyList<AppView>> WithUpdateChecksAsync(
        IReadOnlyList<AppView> views, CancellationToken ct = default)
    {
        return await Task.WhenAll(views.Select(v => CheckForUpdateAsync(v, ct)));
    }

    private async Task<AppView> CheckForUpdateAsync(AppView view, CancellationToken ct)
    {
        if (view.Status != AppStatus.Installed) return view;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(UpdateCheckTimeout);
        try
        {
            return await _installer.IsUpdateAvailableAsync(view.Entry.Id, timeout.Token)
                ? view with { Status = AppStatus.UpdateAvailable }
                : view;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return view with { UpdateCheckFailed = true };
        }
    }
}
