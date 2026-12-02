using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CtrfHub.Core.Model;

namespace CtrfHub.Core.Serialization;

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(CtrfReport))]
[JsonSerializable(typeof(TestResult))]
[JsonSerializable(typeof(RetryAttempt))]
[JsonSerializable(typeof(CtrfEnvironment))]
[JsonSerializable(typeof(Tool))]
[JsonSerializable(typeof(List<RunError>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class CtrfJsonContext : JsonSerializerContext;

/// <summary>Reads and writes CTRF documents with System.Text.Json source generation.</summary>
public static class CtrfJson
{
    private static readonly CtrfJsonContext Compact = new(new JsonSerializerOptions(CtrfJsonContext.Default.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    private static readonly CtrfJsonContext Indented = new(new JsonSerializerOptions(CtrfJsonContext.Default.Options)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });

    public static CtrfReport Deserialize(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, Compact.CtrfReport) ?? throw new JsonException("Document is null.");

    public static CtrfReport Deserialize(JsonElement element) =>
        element.Deserialize(Compact.CtrfReport) ?? throw new JsonException("Document is null.");

    public static byte[] SerializeToUtf8(CtrfReport report, bool indented = false) =>
        JsonSerializer.SerializeToUtf8Bytes(report, indented ? Indented.CtrfReport : Compact.CtrfReport);

    public static string Serialize(CtrfReport report, bool indented = false) =>
        JsonSerializer.Serialize(report, indented ? Indented.CtrfReport : Compact.CtrfReport);

    public static string Serialize(TestResult test, bool indented = false) =>
        JsonSerializer.Serialize(test, indented ? Indented.TestResult : Compact.TestResult);

    public static TestResult DeserializeTest(string json) =>
        JsonSerializer.Deserialize(json, Compact.TestResult) ?? throw new JsonException("Test is null.");

    public static string Serialize(List<RunError> errors) => JsonSerializer.Serialize(errors, Compact.ListRunError);

    public static JsonObject ToJsonObject(CtrfEnvironment env) =>
        JsonSerializer.SerializeToNode(env, Compact.CtrfEnvironment)!.AsObject();

    public static CtrfEnvironment EnvironmentFromJsonObject(JsonObject obj) =>
        obj.Deserialize(Compact.CtrfEnvironment)!;

    public static JsonObject ToJsonObject(Tool tool) =>
        JsonSerializer.SerializeToNode(tool, Compact.Tool)!.AsObject();

    public static string SerializeExtra(Dictionary<string, JsonElement> extra) =>
        JsonSerializer.Serialize(extra, Compact.DictionaryStringJsonElement);

    /// <summary>Deep copy through JSON, used by the merge engine so inputs are never mutated.</summary>
    public static TestResult Clone(TestResult test) =>
        JsonSerializer.Deserialize(JsonSerializer.SerializeToUtf8Bytes(test, Compact.TestResult), Compact.TestResult)!;

    public static CtrfReport Clone(CtrfReport report) => Deserialize(SerializeToUtf8(report));

    public static JsonElement ToElement(JsonNode? node) =>
        node is null ? JsonDocument.Parse("null").RootElement.Clone() : JsonSerializer.SerializeToElement(node, JsonNodeContext.Default.JsonNode);
}

[JsonSerializable(typeof(JsonNode))]
internal sealed partial class JsonNodeContext : JsonSerializerContext;
