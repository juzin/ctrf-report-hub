using System.Text.Json;
using Json.Schema;

namespace CtrfHub.Core.Validation;

/// <summary>One problem found in a CTRF document. <see cref="Path"/> is a JSON Pointer (RFC 6901).</summary>
public sealed record ValidationIssue(string Path, string Message);

/// <summary>Validates documents against the official CTRF JSON schema (embedded resource).</summary>
public static class CtrfValidator
{
    private const string ResourceName = "CtrfHub.Core.Schema.ctrf.schema.json";
    private static readonly Uri SchemaUri = new("https://ctrf.io/schema/ctrf.schema.json");

    private static readonly Lazy<JsonSchema> Schema = new(LoadSchema);

    private static readonly EvaluationOptions Options = new()
    {
        OutputFormat = OutputFormat.List,
        RequireFormatValidation = true,
    };

    /// <summary>The raw schema text, e.g. for serving it from the API.</summary>
    public static string SchemaText { get; } = ReadSchemaText();

    public static IReadOnlyList<ValidationIssue> Validate(JsonElement document)
    {
        var results = Schema.Value.Evaluate(document, Options);
        if (results.IsValid) return [];

        var issues = new List<ValidationIssue>();
        Collect(results, issues);
        if (issues.Count == 0) issues.Add(new ValidationIssue("", "Document does not match the CTRF schema."));
        return issues
            .DistinctBy(i => (i.Path, i.Message))
            .OrderBy(i => i.Path, StringComparer.Ordinal)
            .ToList();
    }

    private static void Collect(EvaluationResults results, List<ValidationIssue> issues)
    {
        if (results.Errors is { Count: > 0 } errors)
        {
            var path = results.InstanceLocation.ToString();
            foreach (var (keyword, message) in errors)
            {
                // Applicator keywords only repeat that a child failed; the child carries the real error.
                if (keyword is "properties" or "items" or "$ref" || keyword.Length == 0) continue;
                issues.Add(new ValidationIssue(path, message));
            }
        }

        if (results.Details is { } details)
            foreach (var d in details)
                Collect(d, issues);
    }

    private static JsonSchema LoadSchema() =>
        JsonSchema.FromText(SchemaText, new BuildOptions { SchemaRegistry = new SchemaRegistry() }, SchemaUri);

    private static string ReadSchemaText()
    {
        using var stream = typeof(CtrfValidator).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
