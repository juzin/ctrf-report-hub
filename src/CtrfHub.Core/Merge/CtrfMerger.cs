using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using CtrfHub.Core.Analysis;
using CtrfHub.Core.Model;
using CtrfHub.Core.Serialization;
using CtrfHub.Core.Validation;

namespace CtrfHub.Core.Merge;

[JsonConverter(typeof(JsonStringEnumConverter<MergeStrategy>))]
public enum MergeStrategy
{
    /// <summary>
    /// Shards and parallel jobs: every test from every input is kept. Tests are only collapsed into one
    /// execution when they share a test key and an <c>executionId</c> (spec: known attempts of one
    /// coordinated execution share an executionId), or when <see cref="MergeOptions.Dedupe"/> is set.
    /// </summary>
    Combine,

    /// <summary>
    /// "Rerun failed tests" workflows: tests are deduplicated by test key, the latest execution is final,
    /// earlier executions become <c>retryAttempts</c>, and a pass after a failure is marked flaky.
    /// </summary>
    Rerun,
}

/// <summary>One document to merge.</summary>
/// <param name="Report">The CTRF document. It is never modified.</param>
/// <param name="SourceRef">Optional reference recorded in lineage, e.g. the hub's own report id.</param>
public sealed record MergeInput(CtrfReport Report, string? SourceRef = null);

public sealed record MergeOptions
{
    public MergeStrategy Strategy { get; init; } = MergeStrategy.Combine;

    /// <summary>Combine only: also collapse tests that share a test key but not an executionId.</summary>
    public bool Dedupe { get; init; }

    /// <summary>Optional name written to <c>results.environment.reportName</c>.</summary>
    public string? ReportName { get; init; }

    /// <summary>Clock for the merge timestamp (tests pass a fixed value).</summary>
    public DateTimeOffset? Now { get; init; }

    /// <summary>Report id for the new document. A random UUID when null.</summary>
    public Guid? ReportId { get; init; }
}

/// <summary>A field that had different values in the inputs and was therefore left out of the result.</summary>
public sealed record MergeConflict(string Field, IReadOnlyList<string> Values);

public sealed record MergeStats(int Inputs, int InputTests, int OutputTests, int CollapsedExecutions);

public sealed record MergeResult(
    CtrfReport Report,
    IReadOnlyList<MergeConflict> Conflicts,
    IReadOnlyList<string> Warnings,
    MergeStats Stats);

/// <summary>
/// Merges several CTRF documents into one new, spec-valid document. Inputs are untouched, the summary
/// is always recomputed from the merged tests, and lineage is recorded in <c>provenance</c> and in
/// <c>extra["ctrfhub/merge"]</c>.
/// </summary>
public static class CtrfMerger
{
    public const string MergeExtraKey = CtrfSpec.ExtensionNamespace + "/merge";
    public const string GeneratedBy = "ctrf-hub";

    public static MergeResult Merge(IReadOnlyList<MergeInput> inputs, MergeOptions? options = null)
    {
        options ??= new MergeOptions();
        if (inputs.Count == 0) throw new ArgumentException("At least one report is required.", nameof(inputs));

        var warnings = new List<string>();
        var conflicts = new List<MergeConflict>();

        // Chronological order (by summary.start, then given order) so "later" has a defined meaning.
        var ordered = inputs
            .Select((input, index) => (input, index))
            .OrderBy(x => x.input.Report.Results.Summary.Start)
            .ThenBy(x => x.index)
            .Select(x => x.input)
            .ToList();

        var (tests, collapsed) = MergeTests(ordered, options, warnings);

        var start = ordered.Min(i => i.Report.Results.Summary.Start);
        var stop = ordered.Max(i => i.Report.Results.Summary.Stop);
        var summary = SummaryCalculator.Compute(tests, start, stop);

        var environment = MergeEnvironment(ordered, conflicts);
        if (options.ReportName is { Length: > 0 } name)
        {
            environment ??= new CtrfEnvironment();
            environment.ReportName = name;
        }

        var errors = ordered.SelectMany(i => i.Report.Results.Errors ?? []).ToList();
        var tool = MergeTool(ordered);
        var runIds = ordered.Select(i => i.Report.RunId).Distinct().ToList();
        var runId = runIds is [{ } shared] ? shared : Guid.NewGuid().ToString();
        var now = options.Now ?? DateTimeOffset.UtcNow;
        var reportId = (options.ReportId ?? Guid.NewGuid()).ToString();

        if (ordered.Any(i => i.Report.Insights is not null || i.Report.Baseline is not null))
            warnings.Add("Run-level insights and baseline describe single runs and were not carried into the merged report.");

        var report = new CtrfReport
        {
            ReportFormat = "CTRF",
            SpecVersion = CtrfSpec.CurrentVersion,
            ReportId = reportId,
            RunId = runId,
            Timestamp = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            GeneratedBy = GeneratedBy,
            Provenance = BuildProvenance(ordered, reportId, warnings),
            Extra = AgreeMerge(ordered.Select(i => i.Report.Extra).ToList(), "extra", conflicts),
            Results = new Results
            {
                Tool = tool,
                Summary = summary,
                Tests = tests,
                Environment = environment,
                Errors = errors.Count > 0 ? errors : null,
                Extra = AgreeMerge(ordered.Select(i => i.Report.Results.Extra).ToList(), "results.extra", conflicts),
            },
        };

        report.Extra ??= [];
        report.Extra[MergeExtraKey] = BuildMergeInfo(ordered, options, now, conflicts);

        report = SpecNormalizer.Normalize(report, warnings);

        var inputTests = ordered.Sum(i => i.Report.Results.Tests.Count);
        return new MergeResult(report, conflicts, warnings, new MergeStats(ordered.Count, inputTests, tests.Count, collapsed));
    }

    private static (List<TestResult> Tests, int Collapsed) MergeTests(
        List<MergeInput> ordered, MergeOptions options, List<string> warnings)
    {
        var byKey = options.Strategy == MergeStrategy.Rerun || options.Dedupe;

        // Group executions; groups keep the order in which they first appear.
        var groups = new Dictionary<string, List<Execution>>();
        var order = new List<string>();
        var unique = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var report = ordered[i].Report;
            for (var j = 0; j < report.Results.Tests.Count; j++)
            {
                var test = report.Results.Tests[j];
                var key = TestKey.For(test);
                var group = byKey ? key
                    : test.ExecutionId is { Length: > 0 } exec ? $"{key}|{exec}"
                    : $"#{unique++}";
                if (!groups.TryGetValue(group, out var list))
                {
                    groups[group] = list = [];
                    order.Add(group);
                }

                list.Add(new Execution(test, i, j, report.Results.Summary.Stop));
            }
        }

        var tests = new List<TestResult>(order.Count);
        var collapsed = 0;
        foreach (var g in order)
        {
            var list = groups[g];
            if (list.Count == 1)
            {
                tests.Add(CtrfJson.Clone(list[0].Test));
                continue;
            }

            collapsed += list.Count - 1;
            var sorted = list
                .OrderBy(e => e.Test.Stop ?? e.Test.Start ?? e.ReportStop)
                .ThenBy(e => e.InputIndex)
                .ThenBy(e => e.TestIndex)
                .Select(e => e.Test)
                .ToList();
            tests.Add(Collapse(sorted));
        }

        if (!byKey)
        {
            var duplicateKeys = tests.GroupBy(TestKey.For).Count(g => g.Count() > 1);
            if (duplicateKeys > 0)
                warnings.Add($"{duplicateKeys} test(s) appear more than once without a shared executionId and were kept as separate results. Use the Rerun strategy or dedupe to collapse them.");
        }

        return (tests, collapsed);
    }

    /// <summary>
    /// Turns several executions of one test (oldest first) into a single test object: the last one is
    /// final, all earlier attempts (including their own retryAttempts) become retryAttempts, renumbered
    /// from 1 as the spec requires.
    /// </summary>
    internal static TestResult Collapse(IReadOnlyList<TestResult> executions)
    {
        var final = CtrfJson.Clone(executions[^1]);
        var attempts = new List<RetryAttempt>();
        for (var i = 0; i < executions.Count; i++)
        {
            var t = executions[i];
            if (t.RetryAttempts is { } previous)
                attempts.AddRange(CtrfJson.Clone(t).RetryAttempts!);
            if (i < executions.Count - 1)
                attempts.Add(ToAttempt(CtrfJson.Clone(t)));
        }

        for (var i = 0; i < attempts.Count; i++) attempts[i].Attempt = i + 1;

        final.RetryAttempts = attempts.Count > 0 ? attempts : null;
        final.Retries = attempts.Count > 0 ? attempts.Count : final.Retries is null ? null : 0;
        final.ExecutionId ??= executions.Select(e => e.ExecutionId).FirstOrDefault(e => e is not null);
        final.TestId ??= executions.Select(e => e.TestId).FirstOrDefault(e => e is not null);

        var failedBefore = attempts.Any(a => a.Status == TestStatus.Failed);
        if (final.Status == TestStatus.Passed && failedBefore) final.Flaky = true;
        else if (final.Status != TestStatus.Passed && final.Flaky == true) final.Flaky = false;

        return final;
    }

    private static RetryAttempt ToAttempt(TestResult t) => new()
    {
        AttemptId = t.AttemptId,
        Status = t.Status,
        Duration = t.Duration,
        Message = t.Message,
        Trace = t.Trace,
        AssertionFailures = t.AssertionFailures,
        Line = t.Line,
        Snippet = t.Snippet,
        Stdout = t.Stdout,
        Stderr = t.Stderr,
        Start = t.Start,
        Stop = t.Stop,
        ThreadId = t.ThreadId,
        Attachments = t.Attachments,
        Extra = t.Extra,
    };

    private static Tool MergeTool(List<MergeInput> ordered)
    {
        var tools = ordered.Select(i => CtrfJson.ToJsonObject(i.Report.Results.Tool)).ToList();
        if (tools.Skip(1).All(t => JsonNode.DeepEquals(t, tools[0])))
            return CtrfJson.Clone(ordered[0].Report).Results.Tool;

        var names = ordered.Select(i => i.Report.Results.Tool.Name).Distinct().ToList();
        return new Tool { Name = names.Count == 1 ? names[0] : "merged" };
    }

    private static CtrfEnvironment? MergeEnvironment(List<MergeInput> ordered, List<MergeConflict> conflicts)
    {
        var envs = ordered.Select(i => i.Report.Results.Environment is { } e ? CtrfJson.ToJsonObject(e) : null).ToList();
        if (envs.All(e => e is null)) return null;

        var merged = new JsonObject();
        var keys = envs.Where(e => e is not null).SelectMany(e => e!.Select(p => p.Key)).Distinct().ToList();
        foreach (var key in keys)
        {
            // A merged document spans shards, so a single shardId would be wrong.
            if (key == "shardId" && ordered.Count > 1) continue;

            var values = envs.Where(e => e is not null && e.ContainsKey(key)).Select(e => e![key]).ToList();
            if (key == "extra")
            {
                var extras = values.OfType<JsonObject>().Select(ToDictionary).ToList<Dictionary<string, JsonElement>?>();
                if (AgreeMerge(extras, "environment.extra", conflicts) is { } extra)
                    merged["extra"] = JsonNode.Parse(CtrfJson.SerializeExtra(extra));
                continue;
            }

            if (values.Skip(1).All(v => JsonNode.DeepEquals(v, values[0])))
                merged[key] = values[0]?.DeepClone();
            else
                conflicts.Add(new MergeConflict($"environment.{key}", DistinctText(values)));
        }

        return merged.Count == 0 ? null : CtrfJson.EnvironmentFromJsonObject(merged);
    }

    /// <summary>Keeps a key when every input that has it agrees on the value; records a conflict otherwise.</summary>
    private static Dictionary<string, JsonElement>? AgreeMerge(
        List<Dictionary<string, JsonElement>?> sources, string field, List<MergeConflict> conflicts)
    {
        var present = sources.Where(s => s is not null).Select(s => s!).ToList();
        if (present.Count == 0) return null;

        var result = new Dictionary<string, JsonElement>();
        foreach (var key in present.SelectMany(s => s.Keys).Distinct())
        {
            if (key == MergeExtraKey) continue; // lineage of an earlier merge is replaced, not copied
            var values = present.Where(s => s.ContainsKey(key)).Select(s => s[key]).ToList();
            if (values.Skip(1).All(v => JsonElement.DeepEquals(v, values[0])))
                result[key] = values[0].Clone();
            else
                conflicts.Add(new MergeConflict($"{field}.{key}", values.Select(v => v.GetRawText()).Distinct().ToList()));
        }

        return result.Count > 0 ? result : null;
    }

    private static Provenance? BuildProvenance(List<MergeInput> ordered, string reportId, List<string> warnings)
    {
        // Spec 20.1: list every direct source, or omit provenance if any source lacks a reportId.
        var ids = ordered.Select(i => i.Report.ReportId).ToList();
        if (ids.Any(id => id is null || !Guid.TryParse(id, out _)))
        {
            warnings.Add("Some inputs have no reportId, so provenance was omitted (spec 20.1). Lineage is still recorded in extra[\"ctrfhub/merge\"].");
            return null;
        }

        var distinct = ids.Select(id => id!)
            .DistinctBy(id => id.ToLowerInvariant())
            .Where(id => !string.Equals(id, reportId, StringComparison.OrdinalIgnoreCase))
            .Select(id => new ProvenanceInput { ReportId = id })
            .ToList();
        return new Provenance { Inputs = distinct };
    }

    private static JsonElement BuildMergeInfo(
        List<MergeInput> ordered, MergeOptions options, DateTimeOffset now, List<MergeConflict> conflicts)
    {
        var sources = new JsonArray();
        long cpu = 0;
        foreach (var input in ordered)
        {
            var r = input.Report;
            var s = r.Results.Summary;
            cpu += s.Duration ?? Math.Max(0, s.Stop - s.Start);
            var src = new JsonObject
            {
                ["reportId"] = r.ReportId,
                ["ref"] = input.SourceRef,
                ["specVersion"] = r.SpecVersion,
                ["runId"] = r.RunId,
                ["tool"] = r.Results.Tool.Name,
                ["toolVersion"] = r.Results.Tool.Version,
                ["shardId"] = r.Results.Environment?.ShardId,
                ["tests"] = r.Results.Tests.Count,
            };
            foreach (var k in src.Where(p => p.Value is null).Select(p => p.Key).ToList()) src.Remove(k);
            sources.Add(src);
        }

        var info = new JsonObject
        {
            ["strategy"] = options.Strategy.ToString().ToLowerInvariant(),
            ["dedupe"] = options.Dedupe,
            ["mergedAt"] = now.UtcDateTime.ToString("O"),
            ["cpuDuration"] = cpu,
            ["sources"] = sources,
        };
        if (conflicts.Count > 0)
        {
            var c = new JsonObject();
            foreach (var conflict in conflicts)
                c[conflict.Field] = new JsonArray(conflict.Values.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
            info["conflicts"] = c;
        }

        return CtrfJson.ToElement(info);
    }

    private static Dictionary<string, JsonElement> ToDictionary(JsonObject obj) =>
        obj.ToDictionary(p => p.Key, p => CtrfJson.ToElement(p.Value));

    private static List<string> DistinctText(IEnumerable<JsonNode?> values) =>
        values.Select(v => v is JsonValue jv && jv.GetValueKind() == JsonValueKind.String ? jv.GetValue<string>() : v?.ToJsonString() ?? "null")
            .Distinct()
            .ToList();

    private sealed record Execution(TestResult Test, int InputIndex, int TestIndex, long ReportStop);
}
