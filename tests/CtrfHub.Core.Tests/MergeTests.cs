using System.Text.Json;
using System.Text.Json.Nodes;
using CtrfHub.Core.Merge;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;
using CtrfHub.Core.Validation;
using static CtrfHub.Core.Tests.Fixture;

namespace CtrfHub.Core.Tests;

public class MergeTests
{
    private static void AssertSpecValid(CtrfReport report)
    {
        using var doc = JsonDocument.Parse(CtrfJson.SerializeToUtf8(report));
        var issues = CtrfValidator.Validate(doc.RootElement);
        Assert.True(issues.Count == 0, string.Join("\n", issues));
    }

    [Theory]
    [InlineData(MergeStrategy.Rerun)]
    [InlineData(MergeStrategy.Combine)] // shared executionId => same execution, also collapsed
    public void Coordinated_retry_example_D8_produces_the_official_merged_report(MergeStrategy strategy)
    {
        var initial = Report("coordinated-retry-initial.json");
        var rerun = Report("coordinated-retry-rerun.json");
        var expected = Node("coordinated-retry-merged.json");

        var result = CtrfMerger.Merge([new(rerun), new(initial)], new MergeOptions { Strategy = strategy });
        var actual = ToNode(result.Report);

        Assert.True(JsonNode.DeepEquals(expected["results"]!["tests"], actual["results"]!["tests"]),
            actual["results"]!["tests"]!.ToJsonString());
        var summary = result.Report.Results.Summary;
        Assert.Equal((2, 2, 0, 1), (summary.Tests, summary.Passed, summary.Failed, summary.Flaky!.Value));
        Assert.Equal((1700000000000, 1700000000550, 550L), (summary.Start, summary.Stop, summary.Duration!.Value));
        Assert.Equal("coordinated-example-run", result.Report.RunId);
        Assert.Equal(
            ["aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa", "bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"],
            result.Report.Provenance!.Inputs.Select(i => i.ReportId).Order());
        Assert.NotEqual(initial.ReportId, result.Report.ReportId);
        Assert.Equal(1, result.Stats.CollapsedExecutions);
        AssertSpecValid(result.Report);
    }

    [Fact]
    public void Combine_keeps_all_shard_tests_and_recomputes_summary()
    {
        var a = Make(Guid.NewGuid().ToString(), Test("a1", "passed"), Test("a2", "failed"));
        a.Results.Summary = new Summary { Tests = 99, Passed = 99, Start = 1000, Stop = 5000, Duration = 4000 };
        a.Results.Environment = new CtrfEnvironment { BranchName = "main", ShardId = "1", Commit = "abc" };
        var b = Make(Guid.NewGuid().ToString(), Test("b1", "skipped"));
        b.Results.Summary = new Summary { Tests = 1, Start = 2000, Stop = 7000, Duration = 5000 };
        b.Results.Environment = new CtrfEnvironment { BranchName = "main", ShardId = "2", Commit = "def" };

        var result = CtrfMerger.Merge([new(a, "hub-a"), new(b, "hub-b")]);
        var r = result.Report;

        Assert.Equal(3, r.Results.Tests.Count);
        Assert.Equal((3, 1, 1, 1), (r.Results.Summary.Tests, r.Results.Summary.Passed, r.Results.Summary.Failed, r.Results.Summary.Skipped));
        Assert.Equal((1000L, 7000L, 6000L), (r.Results.Summary.Start, r.Results.Summary.Stop, r.Results.Summary.Duration!.Value));
        Assert.Equal("main", r.Results.Environment!.BranchName);
        Assert.Null(r.Results.Environment.ShardId);
        Assert.Null(r.Results.Environment.Commit);
        var conflict = Assert.Single(result.Conflicts);
        Assert.Equal("environment.commit", conflict.Field);
        Assert.Equal(["abc", "def"], conflict.Values);

        var info = r.Extra![CtrfMerger.MergeExtraKey];
        Assert.Equal(9000, info.GetProperty("cpuDuration").GetInt64());
        Assert.Equal("hub-a", info.GetProperty("sources")[0].GetProperty("ref").GetString());
        Assert.Equal("combine", info.GetProperty("strategy").GetString());
        Assert.Equal(CtrfMerger.GeneratedBy, r.GeneratedBy);
        AssertSpecValid(r);
    }

    [Fact]
    public void Combine_keeps_duplicates_without_execution_id_unless_dedupe()
    {
        var a = Make(null, Test("same", "failed", stop: 1500));
        var b = Make(null, Test("same", "passed", stop: 1900));

        var combined = CtrfMerger.Merge([new(a), new(b)]);
        Assert.Equal(2, combined.Report.Results.Tests.Count);
        Assert.Contains(combined.Warnings, w => w.Contains("more than once"));
        Assert.Contains(combined.Warnings, w => w.Contains("provenance was omitted"));
        Assert.Null(combined.Report.Provenance);

        var deduped = CtrfMerger.Merge([new(a), new(b)], new MergeOptions { Dedupe = true });
        var test = Assert.Single(deduped.Report.Results.Tests);
        Assert.Equal("passed", test.Status);
        Assert.True(test.Flaky);
    }

    [Fact]
    public void Rerun_picks_latest_execution_and_numbers_attempts_from_one()
    {
        var first = Make(Guid.NewGuid().ToString(),
            Test("checkout", "failed", "t-checkout", stop: 1100),
            Test("login", "passed", "t-login", stop: 1200));
        first.Results.Tests[0].Retries = 1;
        first.Results.Tests[0].RetryAttempts = [new RetryAttempt { Attempt = 1, Status = "failed", Message = "first" }];
        first.Results.Tests[0].Message = "second";

        var second = Make(Guid.NewGuid().ToString(), Test("checkout", "failed", "t-checkout", stop: 3000));
        second.Results.Summary = new Summary { Start = 2500, Stop = 3100 };
        second.Results.Tests[0].Message = "third";

        var result = CtrfMerger.Merge([new(second), new(first)], new MergeOptions { Strategy = MergeStrategy.Rerun });

        Assert.Equal(2, result.Report.Results.Tests.Count);
        var checkout = result.Report.Results.Tests.Single(t => t.Name == "checkout");
        Assert.Equal("failed", checkout.Status);
        Assert.Equal("third", checkout.Message);
        Assert.Equal(2, checkout.Retries);
        Assert.Equal([1, 2], checkout.RetryAttempts!.Select(a => a.Attempt));
        Assert.Equal(["first", "second"], checkout.RetryAttempts!.Select(a => a.Message));
        Assert.NotEqual(true, checkout.Flaky);
        Assert.Equal(1, result.Report.Results.Summary.Failed);
        Assert.Equal(0, result.Report.Results.Summary.Flaky);
        AssertSpecValid(result.Report);
    }

    [Fact]
    public void Merge_does_not_modify_inputs()
    {
        var a = Report("coordinated-retry-initial.json");
        var before = CtrfJson.Serialize(a);

        CtrfMerger.Merge([new(a), new(Report("coordinated-retry-rerun.json"))], new MergeOptions { Strategy = MergeStrategy.Rerun });

        Assert.Equal(before, CtrfJson.Serialize(a));
    }

    [Fact]
    public void Different_tools_become_merged_and_errors_are_concatenated()
    {
        var a = Report("with-retries.json");
        var b = Report("comprehensive.json");

        var result = CtrfMerger.Merge([new(a), new(b)]);

        Assert.Equal("example-runner", result.Report.Results.Tool.Name);
        Assert.Null(result.Report.Results.Tool.Version);
        Assert.Equal(
            (a.Results.Errors?.Count ?? 0) + (b.Results.Errors?.Count ?? 0),
            result.Report.Results.Errors?.Count ?? 0);
        Assert.Null(result.Report.Insights);
        AssertSpecValid(result.Report);
    }

    [Fact]
    public void Unknown_fields_in_inputs_keep_the_merged_report_spec_valid()
    {
        var a = Make(Guid.NewGuid().ToString(), Test("x", "passed"));
        a.Results.Tests[0].Unknown = new() { ["vendorField"] = JsonDocument.Parse("42").RootElement };
        var b = Make(Guid.NewGuid().ToString(), Test("y", "passed"));

        var result = CtrfMerger.Merge([new(a), new(b)]);

        var x = result.Report.Results.Tests.Single(t => t.Name == "x");
        Assert.Null(x.Unknown);
        Assert.Equal(42, x.Extra![SpecNormalizer.UnmappedKey].GetProperty("vendorField").GetInt32());
        AssertSpecValid(result.Report);
    }
}
