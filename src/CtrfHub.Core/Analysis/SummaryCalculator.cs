using CtrfHub.Core.Model;

namespace CtrfHub.Core.Analysis;

/// <summary>Computes a CTRF summary from a tests array (never by adding up input summaries).</summary>
public static class SummaryCalculator
{
    public static Summary Compute(IReadOnlyCollection<TestResult> tests, long start, long stop)
    {
        var summary = new Summary
        {
            Tests = tests.Count,
            Start = start,
            Stop = Math.Max(start, stop),
        };
        summary.Duration = summary.Stop - summary.Start;

        var flaky = 0;
        foreach (var t in tests)
        {
            switch (t.Status)
            {
                case TestStatus.Passed: summary.Passed++; break;
                case TestStatus.Failed: summary.Failed++; break;
                case TestStatus.Skipped: summary.Skipped++; break;
                case TestStatus.Pending: summary.Pending++; break;
                default: summary.Other++; break;
            }

            if (IsFlaky(t)) flaky++;
        }

        summary.Flaky = flaky;
        var suites = tests.Where(t => t.Suite is { Count: > 0 })
            .Select(t => string.Join("\u001f", t.Suite!))
            .Distinct()
            .Count();
        if (suites > 0) summary.Suites = suites;
        return summary;
    }

    /// <summary>Spec 9.23: flaky only if the final status is passed and an earlier attempt failed.</summary>
    public static bool IsFlaky(TestResult t) =>
        t.Status == TestStatus.Passed &&
        (t.Flaky == true || t.RetryAttempts?.Any(a => a.Status == TestStatus.Failed) == true);
}
