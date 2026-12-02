using System.Text.Json;
using System.Text.Json.Nodes;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;

namespace CtrfHub.Core.Validation;

/// <summary>
/// Makes a document this server writes spec-valid without losing data: properties that the schema
/// does not allow on an object are moved into that object's <c>extra</c> under the
/// <c>ctrfhub/unmapped</c> key (spec 4.4 / 4.6). Objects without an <c>extra</c> slot drop them.
/// The walk is driven by the embedded schema, so it follows schema updates automatically.
/// </summary>
public static class SpecNormalizer
{
    public const string UnmappedKey = CtrfSpec.ExtensionNamespace + "/unmapped";

    private static readonly Lazy<JsonObject> SchemaRoot = new(() => JsonNode.Parse(CtrfValidator.SchemaText)!.AsObject());

    public static CtrfReport Normalize(CtrfReport report, List<string> warnings)
    {
        var node = JsonNode.Parse(CtrfJson.SerializeToUtf8(report))!.AsObject();
        Walk(node, SchemaRoot.Value, "", warnings);
        return CtrfJson.Deserialize(JsonSerializer.SerializeToElement(node, JsonNodeContext.Default.JsonNode));
    }

    private static void Walk(JsonNode? node, JsonObject schema, string path, List<string> warnings)
    {
        schema = Resolve(schema);
        switch (node)
        {
            case JsonObject obj when schema["properties"] is JsonObject props:
                if (schema["additionalProperties"] is JsonValue ap && ap.GetValueKind() == JsonValueKind.False)
                    MoveUnknown(obj, props, path, warnings);
                foreach (var (name, propSchema) in props)
                    if (propSchema is JsonObject ps && obj[name] is { } child)
                        Walk(child, ps, $"{path}/{name}", warnings);
                break;

            case JsonArray arr when schema["items"] is JsonObject items:
                for (var i = 0; i < arr.Count; i++)
                    Walk(arr[i], items, $"{path}/{i}", warnings);
                break;
        }
    }

    private static void MoveUnknown(JsonObject obj, JsonObject props, string path, List<string> warnings)
    {
        var unknown = obj.Select(p => p.Key).Where(k => !props.ContainsKey(k)).ToList();
        if (unknown.Count == 0) return;

        JsonObject? target = null;
        if (props.ContainsKey("extra"))
        {
            if (obj["extra"] is null) obj["extra"] = new JsonObject();
            if (obj["extra"] is JsonObject extra)
            {
                if (extra[UnmappedKey] is not JsonObject moved)
                    extra[UnmappedKey] = moved = new JsonObject();
                target = moved;
            }
        }

        foreach (var key in unknown)
        {
            var value = obj[key];
            obj.Remove(key);
            if (target is not null)
            {
                target[key] = value;
                warnings.Add($"{path}/{key}: unknown property moved to {path}/extra/{UnmappedKey}.");
            }
            else
            {
                warnings.Add($"{path}/{key}: unknown property dropped (object has no extra).");
            }
        }
    }

    private static JsonObject Resolve(JsonObject schema)
    {
        // Only local refs ("#/definitions/x") exist in the CTRF schema.
        while (schema["$ref"] is JsonValue r && r.GetValue<string>() is { } reference && reference.StartsWith("#/"))
        {
            JsonNode? cur = SchemaRoot.Value;
            foreach (var part in reference[2..].Split('/'))
                cur = cur?[part];
            if (cur is not JsonObject resolved) break;
            schema = resolved;
        }

        return schema;
    }
}
