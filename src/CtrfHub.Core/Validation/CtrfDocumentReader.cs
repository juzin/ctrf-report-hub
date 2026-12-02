using System.Text.Json;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;

namespace CtrfHub.Core.Validation;

/// <summary>Result of reading an uploaded document.</summary>
/// <param name="Report">The parsed report, or null when <see cref="Errors"/> is not empty.</param>
/// <param name="Errors">Problems that make the document unusable (always fatal).</param>
/// <param name="Warnings">Schema violations tolerated in lenient mode.</param>
public sealed record CtrfReadResult(
    CtrfReport? Report,
    IReadOnlyList<ValidationIssue> Errors,
    IReadOnlyList<ValidationIssue> Warnings)
{
    public bool IsSuccess => Report is not null && Errors.Count == 0;
}

/// <summary>
/// Parses and validates CTRF documents.
/// <para>
/// Lenient mode (default): only structural problems that prevent indexing are errors
/// (not JSON, wrong <c>reportFormat</c>, missing <c>results.tool/summary/tests</c>, wrong value types).
/// All other schema violations, such as unknown properties or an old <c>specVersion</c>, become warnings
/// and the document is accepted. Strict mode turns every schema violation into an error.
/// </para>
/// </summary>
public static class CtrfDocumentReader
{
    public static CtrfReadResult Read(ReadOnlySpan<byte> utf8Json, bool strict = false)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(utf8Json.ToArray(), new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 256,
            });
        }
        catch (JsonException ex)
        {
            return Fail(new ValidationIssue("", $"Invalid JSON: {ex.Message}"));
        }

        using (doc)
            return Read(doc.RootElement, strict);
    }

    public static CtrfReadResult Read(JsonElement root, bool strict = false)
    {
        var structural = CheckStructure(root);
        if (structural.Count > 0) return new CtrfReadResult(null, structural, []);

        var schemaIssues = CtrfValidator.Validate(root);
        if (strict && schemaIssues.Count > 0) return new CtrfReadResult(null, schemaIssues, []);

        CtrfReport report;
        try
        {
            report = CtrfJson.Deserialize(root);
        }
        catch (JsonException ex)
        {
            var path = ex.Path is { Length: > 0 } p ? JsonPathToPointer(p) : "";
            return Fail(new ValidationIssue(path, $"Value has the wrong type: {ex.Message}"));
        }

        return new CtrfReadResult(report, [], schemaIssues);
    }

    private static CtrfReadResult Fail(ValidationIssue issue) => new(null, [issue], []);

    private static List<ValidationIssue> CheckStructure(JsonElement root)
    {
        var issues = new List<ValidationIssue>();
        if (root.ValueKind != JsonValueKind.Object)
        {
            issues.Add(new("", "Document must be a JSON object."));
            return issues;
        }

        if (!root.TryGetProperty("reportFormat", out var format) || format.ValueKind != JsonValueKind.String ||
            format.GetString() != "CTRF")
            issues.Add(new("/reportFormat", "reportFormat must be \"CTRF\"."));

        if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Object)
        {
            issues.Add(new("/results", "results object is required."));
            return issues;
        }

        if (!results.TryGetProperty("tool", out var tool) || tool.ValueKind != JsonValueKind.Object)
            issues.Add(new("/results/tool", "results.tool object is required."));
        if (!results.TryGetProperty("summary", out var summary) || summary.ValueKind != JsonValueKind.Object)
            issues.Add(new("/results/summary", "results.summary object is required."));
        if (!results.TryGetProperty("tests", out var tests) || tests.ValueKind != JsonValueKind.Array)
        {
            issues.Add(new("/results/tests", "results.tests array is required."));
            return issues;
        }

        var i = 0;
        foreach (var test in tests.EnumerateArray())
        {
            if (test.ValueKind != JsonValueKind.Object)
                issues.Add(new($"/results/tests/{i}", "Each test must be an object."));
            else if (!test.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String)
                issues.Add(new($"/results/tests/{i}/name", "Each test needs a name."));
            if (issues.Count >= 50) break;
            i++;
        }

        return issues;
    }

    /// <summary>Turns System.Text.Json's "$.results.tests[3].duration" into "/results/tests/3/duration".</summary>
    internal static string JsonPathToPointer(string path)
    {
        var p = path.TrimStart('$');
        var sb = new System.Text.StringBuilder();
        var i = 0;
        while (i < p.Length)
        {
            if (p[i] == '.')
            {
                i++;
                var start = i;
                while (i < p.Length && p[i] != '.' && p[i] != '[') i++;
                sb.Append('/').Append(p, start, i - start);
            }
            else if (p[i] == '[')
            {
                var end = p.IndexOf(']', i);
                if (end < 0) break;
                var inner = p.Substring(i + 1, end - i - 1).Trim('\'');
                sb.Append('/').Append(inner);
                i = end + 1;
            }
            else i++;
        }

        return sb.ToString();
    }
}
