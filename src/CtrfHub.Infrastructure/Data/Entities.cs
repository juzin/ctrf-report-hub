namespace CtrfHub.Infrastructure.Data;

public sealed class Project
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Slug { get; set; }
    public required string Name { get; set; }

    /// <summary>When true, any schema violation rejects an upload. Otherwise they are stored as warnings.</summary>
    public bool StrictValidation { get; set; }

    public int? RetentionDays { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string CreatedBy { get; set; } = "anonymous";

    public List<Report> Reports { get; set; } = [];
}

/// <summary>CI credential for a project. Created in v1 but not checked until authentication is switched on.</summary>
public sealed class ApiToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    public string[] Scopes { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
}

public enum ReportSource
{
    Api,
    Upload,
    Merge,
}

/// <summary>One stored CTRF document. Summary and environment are copied out of the document for fast lists.</summary>
public sealed class Report
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public string? CtrfReportId { get; set; }
    public string? RunId { get; set; }
    public required string SpecVersion { get; set; }
    public required string ToolName { get; set; }
    public string? ToolVersion { get; set; }
    public string? GeneratedBy { get; set; }

    /// <summary>The document's own timestamp, if it had one.</summary>
    public DateTimeOffset? Timestamp { get; set; }

    /// <summary>Sort key for lists: document timestamp, else summary start, else upload time.</summary>
    public DateTimeOffset OccurredAt { get; set; }

    public DateTimeOffset UploadedAt { get; set; } = DateTimeOffset.UtcNow;

    public long Start { get; set; }
    public long Stop { get; set; }
    public long Duration { get; set; }
    public int Tests { get; set; }
    public int Passed { get; set; }
    public int Failed { get; set; }
    public int Skipped { get; set; }
    public int Pending { get; set; }
    public int Other { get; set; }
    public int Flaky { get; set; }

    public string? ReportName { get; set; }
    public string? AppName { get; set; }
    public string? AppVersion { get; set; }
    public string? Branch { get; set; }
    public string? Commit { get; set; }
    public string? BuildName { get; set; }
    public long? BuildNumber { get; set; }
    public string? BuildUrl { get; set; }
    public string? RepositoryName { get; set; }
    public string? RepositoryUrl { get; set; }
    public string? TestEnvironment { get; set; }

    /// <summary>results.environment as JSON (jsonb).</summary>
    public string? Environment { get; set; }

    /// <summary>results.errors as JSON (jsonb).</summary>
    public string? RunErrors { get; set; }

    public int RunErrorCount { get; set; }

    /// <summary>Schema warnings accepted in lenient mode, as JSON (jsonb).</summary>
    public string? Warnings { get; set; }

    public int WarningCount { get; set; }

    public ReportSource Source { get; set; }
    public string? FileName { get; set; }
    public required string BlobKey { get; set; }
    public long SizeBytes { get; set; }
    public required string Sha256 { get; set; }
    public string[] Labels { get; set; } = [];
    public string CreatedBy { get; set; } = "anonymous";
}

/// <summary>One test of a stored report. <see cref="Details"/> keeps the full CTRF test object.</summary>
public sealed class TestResultRow
{
    public long Id { get; set; }
    public Guid ReportId { get; set; }
    public int Position { get; set; }
    public required string TestKey { get; set; }
    public string? TestId { get; set; }
    public string? ExecutionId { get; set; }
    public required string Name { get; set; }
    public string[]? Suite { get; set; }
    public string? FilePath { get; set; }
    public required string Status { get; set; }
    public string? RawStatus { get; set; }
    public long Duration { get; set; }
    public long? Start { get; set; }
    public long? Stop { get; set; }
    public bool Flaky { get; set; }
    public int Retries { get; set; }
    public string? Message { get; set; }
    public string? Trace { get; set; }
    public string[]? Tags { get; set; }
    public string? Type { get; set; }
    public string? Browser { get; set; }
    public string? Device { get; set; }

    /// <summary>The complete CTRF test object (jsonb): stdout, steps, attempts, attachments, extra.</summary>
    public required string Details { get; set; }
}

/// <summary>Which stored reports a merged report was built from.</summary>
public sealed class ReportLineage
{
    public Guid MergedReportId { get; set; }
    public Guid SourceReportId { get; set; }
    public int Position { get; set; }
}
