using System.Text.Json.Nodes;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;

namespace CtrfHub.Core.Tests;

internal static class Fixture
{
    public static string Dir => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static IEnumerable<string> OfficialExamples => Directory.GetFiles(Dir, "*.json").Select(Path.GetFileName)!;

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path.Combine(Dir, name));

    public static CtrfReport Report(string name) => CtrfJson.Deserialize(Bytes(name));

    public static JsonNode Node(string name) => JsonNode.Parse(Bytes(name))!;

    public static JsonNode ToNode(CtrfReport r) => JsonNode.Parse(CtrfJson.SerializeToUtf8(r))!;

    public static CtrfReport Make(string? reportId, params TestResult[] tests) => new()
    {
        ReportId = reportId,
        Results = new Results
        {
            Tool = new Tool { Name = "jest", Version = "30.0.0" },
            Summary = new Summary { Tests = tests.Length, Start = 1000, Stop = 2000 },
            Tests = tests.ToList(),
        },
    };

    public static TestResult Test(string name, string status, string? testId = null, long? stop = null) => new()
    {
        Name = name, Status = status, Duration = 10, TestId = testId, Stop = stop,
    };
}
