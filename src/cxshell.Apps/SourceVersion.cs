namespace cxshell.Apps;

/// <summary>Versions of apps built from source: a fixed prefix and the commit they were built from.</summary>
public static class SourceVersion
{
    public const string Prefix = "0.0.0+src.";
    private const int FullHashLength = 40;
    private const int MinHashLength = 7;

    /// <summary>
    /// The version of the newest commit in the output of <c>git ls-remote</c>, or null. The output can
    /// also hold warnings, and other branches whose name ends the same way.
    /// </summary>
    public static string? FromLsRemote(IEnumerable<string> lines, string? reference)
    {
        var refs = lines.Select(l => l.Split('\t'))
            .Where(p => p.Length == 2 && p[0].Length >= FullHashLength && p[0].All(char.IsAsciiHexDigit))
            .ToList();
        var exact = refs.FirstOrDefault(p => p[1] == $"refs/heads/{reference}")
            ?? refs.FirstOrDefault(p => p[1] == $"refs/tags/{reference}")
            ?? refs.FirstOrDefault();
        return exact == null ? null : Prefix + exact[0];
    }

    /// <summary>
    /// True when both name the same version. An installed source app records a short commit hash and the
    /// newest one is a full hash, so those match when one starts with the other.
    /// </summary>
    public static bool IsSame(string? installed, string latest)
    {
        if (string.Equals(installed, latest, StringComparison.Ordinal)) return true;
        if (installed == null
            || !installed.StartsWith(Prefix, StringComparison.Ordinal)
            || !latest.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var (a, b) = (installed[Prefix.Length..], latest[Prefix.Length..]);
        return Math.Min(a.Length, b.Length) >= MinHashLength
            && (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase));
    }
}
