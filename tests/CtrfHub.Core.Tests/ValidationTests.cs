using System.Text;
using System.Text.Json.Nodes;
using CtrfHub.Core.Serialization;
using CtrfHub.Core.Validation;

namespace CtrfHub.Core.Tests;

public class ValidationTests
{
    public static TheoryData<string> Examples => new(Fixture.OfficialExamples);

    [Theory]
    [MemberData(nameof(Examples))]
    public void Official_examples_are_valid(string file)
    {
        var result = CtrfDocumentReader.Read(Fixture.Bytes(file), strict: true);

        Assert.True(result.IsSuccess, string.Join("\n", result.Errors));
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [MemberData(nameof(Examples))]
    public void Round_trip_keeps_every_field(string file)
    {
        var original = Fixture.Node(file);
        var roundTripped = Fixture.ToNode(Fixture.Report(file));

        Assert.True(JsonNode.DeepEquals(original, roundTripped),
            $"Expected:\n{original.ToJsonString()}\nActual:\n{roundTripped.ToJsonString()}");
    }

    [Fact]
    public void Unknown_property_is_a_warning_in_lenient_mode_and_is_preserved()
    {
        var node = Fixture.Node("minimal.json");
        node["results"]!["tests"]![0]!["customField"] = "kept";
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());

        var lenient = CtrfDocumentReader.Read(bytes);
        Assert.True(lenient.IsSuccess);
        var warning = Assert.Single(lenient.Warnings);
        Assert.Equal("/results/tests/0", warning.Path);
        Assert.Equal("\"kept\"", lenient.Report!.Results.Tests[0].Unknown!["customField"].GetRawText());
        Assert.Contains("\"customField\":\"kept\"", CtrfJson.Serialize(lenient.Report));

        var strict = CtrfDocumentReader.Read(bytes, strict: true);
        Assert.False(strict.IsSuccess);
        Assert.NotEmpty(strict.Errors);
    }

    [Fact]
    public void Old_spec_version_and_missing_summary_fields_are_tolerated()
    {
        const string json = """
            {"reportFormat":"CTRF","specVersion":"0.0.0","results":{"tool":{"name":"x"},
             "summary":{"tests":1,"passed":1,"failed":0,"skipped":0,"pending":0,"other":0},
             "tests":[{"name":"a","status":"passed","duration":1}]}}
            """;
        var result = CtrfDocumentReader.Read(Encoding.UTF8.GetBytes(json));

        Assert.True(result.IsSuccess);
        Assert.Contains(result.Warnings, w => w.Path == "/results/summary");
    }

    [Theory]
    [InlineData("not json", "")]
    [InlineData("[]", "")]
    [InlineData("""{"reportFormat":"JUNIT","results":{"tool":{},"summary":{},"tests":[]}}""", "/reportFormat")]
    [InlineData("""{"reportFormat":"CTRF","specVersion":"0.3.0"}""", "/results")]
    [InlineData("""{"reportFormat":"CTRF","results":{"tool":{"name":"x"},"summary":{}}}""", "/results/tests")]
    [InlineData("""{"reportFormat":"CTRF","results":{"tool":{"name":"x"},"summary":{},"tests":[{"status":"passed"}]}}""", "/results/tests/0/name")]
    public void Structural_problems_are_errors(string json, string path)
    {
        var result = CtrfDocumentReader.Read(Encoding.UTF8.GetBytes(json));

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Errors, e => e.Path == path);
    }

    [Fact]
    public void Wrong_value_type_is_an_error_with_a_pointer()
    {
        var node = Fixture.Node("minimal.json");
        node["results"]!["tests"]![0]!["duration"] = "slow";

        var result = CtrfDocumentReader.Read(Encoding.UTF8.GetBytes(node.ToJsonString()));

        Assert.False(result.IsSuccess);
        Assert.Equal("/results/tests/0/duration", Assert.Single(result.Errors).Path);
    }

    [Fact]
    public void Normalizer_moves_unknown_properties_into_extra()
    {
        var node = Fixture.Node("minimal.json");
        node["topLevelOops"] = 1;
        node["results"]!["tests"]![0]!["customField"] = "kept";
        var report = CtrfJson.Deserialize(Encoding.UTF8.GetBytes(node.ToJsonString()));

        var warnings = new List<string>();
        var normalized = SpecNormalizer.Normalize(report, warnings);

        Assert.Equal(2, warnings.Count);
        var json = JsonNode.Parse(CtrfJson.Serialize(normalized))!;
        Assert.Equal("kept", (string?)json["results"]!["tests"]![0]!["extra"]![SpecNormalizer.UnmappedKey]!["customField"]);
        Assert.Equal(1, (int?)json["extra"]![SpecNormalizer.UnmappedKey]!["topLevelOops"]);
        Assert.Empty(CtrfValidator.Validate(System.Text.Json.JsonDocument.Parse(CtrfJson.Serialize(normalized)).RootElement));
    }
}
