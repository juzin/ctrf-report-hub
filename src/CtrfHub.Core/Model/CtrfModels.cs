using System.Text.Json;
using System.Text.Json.Serialization;

namespace CtrfHub.Core.Model;

// C# model of the CTRF document (schema in Schema/ctrf.schema.json, spec v0.3.0).
//
// Every object mirrors one object of the official JSON schema. CtrfSchemaCoverageTests checks that
// each schema property has a matching C# property, so the two cannot silently drift apart.
//
// Properties the schema does not define are never dropped: they land in [JsonExtensionData]
// (`Unknown`) and are written back unchanged, so a document survives a read/write round trip.

/// <summary>Base for all CTRF objects: keeps properties the model does not know about.</summary>
public abstract class CtrfObject
{
    /// <summary>Properties not defined by the CTRF schema (outside <c>extra</c>). Preserved on round trip.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>Root CTRF document.</summary>
public sealed class CtrfReport : CtrfObject
{
    public string ReportFormat { get; set; } = "CTRF";
    public string SpecVersion { get; set; } = CtrfSpec.CurrentVersion;
    public string? ReportId { get; set; }
    public string? RunId { get; set; }
    public string? Timestamp { get; set; }
    public string? GeneratedBy { get; set; }
    public Provenance? Provenance { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
    public Results Results { get; set; } = new();
    public RunInsights? Insights { get; set; }
    public Baseline? Baseline { get; set; }
}

public sealed class Provenance : CtrfObject
{
    public List<ProvenanceInput> Inputs { get; set; } = [];
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class ProvenanceInput : CtrfObject
{
    public string ReportId { get; set; } = "";
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Results : CtrfObject
{
    public Tool Tool { get; set; } = new();
    public Summary Summary { get; set; } = new();
    public List<TestResult> Tests { get; set; } = [];
    public CtrfEnvironment? Environment { get; set; }
    public List<RunError>? Errors { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Tool : CtrfObject
{
    public string Name { get; set; } = "";
    public string? Version { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Summary : CtrfObject
{
    public int Tests { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public int Pending { get; set; }
    public int Other { get; set; }
    public int? Flaky { get; set; }
    public int? Suites { get; set; }
    public long Start { get; set; }
    public long Stop { get; set; }
    public long? Duration { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class TestResult : CtrfObject
{
    public string? Id { get; set; }
    public string? TestId { get; set; }
    public string? ExecutionId { get; set; }
    public string? AttemptId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string Status { get; set; } = TestStatus.Other;
    public long Duration { get; set; }
    public long? Start { get; set; }
    public long? Stop { get; set; }
    public List<string>? Suite { get; set; }
    public string? Message { get; set; }
    public string? Trace { get; set; }
    public List<AssertionFailure>? AssertionFailures { get; set; }
    public string? Snippet { get; set; }
    public string? Ai { get; set; }
    public long? Line { get; set; }
    public string? RawStatus { get; set; }
    public List<string>? Tags { get; set; }
    public Dictionary<string, JsonElement>? Labels { get; set; }
    public string? Type { get; set; }
    public string? FilePath { get; set; }
    public int? Retries { get; set; }
    public List<RetryAttempt>? RetryAttempts { get; set; }
    public bool? Flaky { get; set; }
    public List<string>? Stdout { get; set; }
    public List<string>? Stderr { get; set; }
    public string? ThreadId { get; set; }
    public string? Browser { get; set; }
    public string? Device { get; set; }
    public string? Screenshot { get; set; }
    public List<Attachment>? Attachments { get; set; }
    public Dictionary<string, JsonElement>? Parameters { get; set; }
    public List<Step>? Steps { get; set; }
    public TestInsights? Insights { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class RetryAttempt : CtrfObject
{
    public int Attempt { get; set; }
    public string? AttemptId { get; set; }
    public string Status { get; set; } = TestStatus.Other;
    public long? Duration { get; set; }
    public string? Message { get; set; }
    public string? Trace { get; set; }
    public List<AssertionFailure>? AssertionFailures { get; set; }
    public long? Line { get; set; }
    public string? Snippet { get; set; }
    public List<string>? Stdout { get; set; }
    public List<string>? Stderr { get; set; }
    public long? Start { get; set; }
    public long? Stop { get; set; }
    public string? ThreadId { get; set; }
    public List<Attachment>? Attachments { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class AssertionFailure : CtrfObject
{
    public string? Message { get; set; }
    public string? Trace { get; set; }
    public string? Expected { get; set; }
    public string? Actual { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Attachment : CtrfObject
{
    public string? AttachmentId { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
    public string Path { get; set; } = "";
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Step : CtrfObject
{
    public string Name { get; set; } = "";
    public string Status { get; set; } = TestStatus.Other;
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class CtrfEnvironment : CtrfObject
{
    public string? ReportName { get; set; }
    public string? AppName { get; set; }
    public string? AppVersion { get; set; }
    public string? BuildId { get; set; }
    public string? BuildName { get; set; }
    public long? BuildNumber { get; set; }
    public string? BuildUrl { get; set; }
    public string? RepositoryName { get; set; }
    public string? RepositoryUrl { get; set; }
    public string? Commit { get; set; }
    public string? BranchName { get; set; }
    public string? OsPlatform { get; set; }
    public string? OsRelease { get; set; }
    public string? OsVersion { get; set; }
    public string? TestEnvironment { get; set; }
    public string? ShardId { get; set; }
    public bool? Healthy { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class RunError : CtrfObject
{
    public string? Message { get; set; }
    public string? Trace { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class MetricDelta : CtrfObject
{
    public double? Current { get; set; }
    public double? Baseline { get; set; }
    public double? Change { get; set; }
}

public sealed class RunInsights : CtrfObject
{
    public MetricDelta? PassRate { get; set; }
    public MetricDelta? FailRate { get; set; }
    public MetricDelta? FlakyRate { get; set; }
    public MetricDelta? AverageRunDuration { get; set; }
    public MetricDelta? P95RunDuration { get; set; }
    public MetricDelta? AverageTestDuration { get; set; }
    public long? RunsAnalyzed { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class TestInsights : CtrfObject
{
    public MetricDelta? PassRate { get; set; }
    public MetricDelta? FailRate { get; set; }
    public MetricDelta? FlakyRate { get; set; }
    public MetricDelta? AverageTestDuration { get; set; }
    public MetricDelta? P95TestDuration { get; set; }
    public long? ExecutedInRuns { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public sealed class Baseline : CtrfObject
{
    public string ReportId { get; set; } = "";
    public string? Timestamp { get; set; }
    public string? Source { get; set; }
    public long? BuildNumber { get; set; }
    public string? BuildName { get; set; }
    public string? BuildUrl { get; set; }
    public string? Commit { get; set; }
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public static class TestStatus
{
    public const string Passed = "passed";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
    public const string Pending = "pending";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = [Passed, Failed, Skipped, Pending, Other];
}

public static class CtrfSpec
{
    /// <summary>The CTRF spec version this server writes and validates against.</summary>
    public const string CurrentVersion = "0.3.0";

    /// <summary>Extension key namespace used by this server inside <c>extra</c> objects.</summary>
    public const string ExtensionNamespace = "ctrfhub";
}
