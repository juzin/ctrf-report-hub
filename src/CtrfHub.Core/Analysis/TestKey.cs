using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CtrfHub.Core.Model;

namespace CtrfHub.Core.Analysis;

/// <summary>
/// Stable identity of a test case across runs, used for history, deduplication and merging.
/// <para>
/// Preference order: the CTRF <c>testId</c> when present (the spec defines it as stable across runs);
/// otherwise a hash of file path, suite path and name, plus browser, device and canonical parameters,
/// so the same test on Chrome and Firefox stays two tests. The legacy <c>id</c> is not used.
/// </para>
/// </summary>
public static class TestKey
{
    private const char Sep = '\u001f';

    public static string For(TestResult test)
    {
        if (!string.IsNullOrWhiteSpace(test.TestId))
            return Hash("testId" + Sep + test.TestId);

        var sb = new StringBuilder("path");
        sb.Append(Sep).Append(NormalizePath(test.FilePath));
        sb.Append(Sep).Append(test.Suite is { Count: > 0 } s ? string.Join(" > ", s.Select(x => x.Trim())) : "");
        sb.Append(Sep).Append(test.Name.Trim());
        sb.Append(Sep).Append(test.Browser?.Trim() ?? "");
        sb.Append(Sep).Append(test.Device?.Trim() ?? "");
        sb.Append(Sep).Append(CanonicalParameters(test.Parameters));
        return Hash(sb.ToString());
    }

    private static string NormalizePath(string? path) =>
        string.IsNullOrWhiteSpace(path) ? "" : path.Trim().Replace('\\', '/').TrimStart('.', '/');

    private static string CanonicalParameters(Dictionary<string, JsonElement>? parameters)
    {
        if (parameters is null || parameters.Count == 0) return "";
        return string.Join(",", parameters
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Key + "=" + p.Value.GetRawText()));
    }

    private static string Hash(string value)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(value), hash);
        return Convert.ToHexStringLower(hash[..16]);
    }
}
