using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace cxshell.Apps;

/// <summary>Reads the <c>SHA256SUMS</c> file of a release and checks a download against it.</summary>
public static partial class ReleaseChecksums
{
    public const string FileName = "SHA256SUMS";

    // The separator is optional: some releases were published with the hash and the name joined.
    [GeneratedRegex(@"^([0-9a-fA-F]{64})[ \t]*\*?(\S.*)$")]
    private static partial Regex Line();

    /// <summary>The published hash of <paramref name="assetName"/>, or null when it is not listed.</summary>
    public static string? Find(string sums, string assetName)
    {
        foreach (var raw in sums.Split('\n'))
        {
            var m = Line().Match(raw.Trim());
            if (m.Success && m.Groups[2].Value.Split('/')[^1] == assetName)
                return m.Groups[1].Value;
        }
        return null;
    }

    /// <summary>Throws when the file does not have the expected hash.</summary>
    public static void Verify(string path, string expected)
    {
        using var fs = File.OpenRead(path);
        var hash = Convert.ToHexString(SHA256.HashData(fs));
        if (!hash.Equals(expected.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The download does not match its published checksum. Nothing was installed.");
    }

    /// <summary>
    /// Check a file against the published sums. A release that does not list the file is reported,
    /// not refused, because publishing checksums is optional.
    /// </summary>
    public static void Check(string? sums, string assetName, string path, IProgress<InstallProgress> progress)
    {
        if (sums == null || Find(sums, assetName) is not { } expected)
        {
            progress.Report(new($"No checksum is published for {assetName}, so it was not checked."));
            return;
        }
        Verify(path, expected);
        progress.Report(new($"Checksum of {assetName} is correct."));
    }
}
