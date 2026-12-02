using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using CtrfHub.Core.Model;
using CtrfHub.Core.Validation;

namespace CtrfHub.Core.Tests;

/// <summary>
/// The C# model was derived from the official JSON schema. This test walks the schema and fails if any
/// schema property has no matching C# property, so a schema update cannot be missed silently.
/// </summary>
public class SchemaCoverageTests
{
    private readonly JsonObject _schema = JsonNode.Parse(CtrfValidator.SchemaText)!.AsObject();

    [Fact]
    public void Every_schema_property_exists_in_the_model()
    {
        var missing = new List<string>();
        Walk(_schema, typeof(CtrfReport), "", missing, []);
        Assert.Empty(missing);
    }

    private void Walk(JsonObject schema, Type type, string path, List<string> missing, HashSet<Type> seen)
    {
        schema = Resolve(schema);
        if (schema["properties"] is not JsonObject props || !seen.Add(type)) return;

        foreach (var (name, propSchema) in props)
        {
            var prop = type.GetProperty(char.ToUpperInvariant(name[0]) + name[1..], BindingFlags.Public | BindingFlags.Instance);
            if (prop is null)
            {
                missing.Add($"{path}/{name} (on {type.Name})");
                continue;
            }

            var child = Resolve(propSchema!.AsObject());
            var propType = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            if (typeof(CtrfObject).IsAssignableFrom(propType))
                Walk(child, propType, $"{path}/{name}", missing, seen);
            else if (propType.IsGenericType && typeof(IList).IsAssignableFrom(propType) &&
                     typeof(CtrfObject).IsAssignableFrom(propType.GetGenericArguments()[0]) &&
                     child["items"] is JsonObject items)
                Walk(items, propType.GetGenericArguments()[0], $"{path}/{name}[]", missing, seen);
        }

        seen.Remove(type);
    }

    private JsonObject Resolve(JsonObject s) =>
        s["$ref"]?.GetValue<string>() is { } r ? _schema["definitions"]![r.Split('/').Last()]!.AsObject() : s;
}
