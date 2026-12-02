using System.Text.Json;
using CtrfHub.Core.Merge;
using CtrfHub.Core.Serialization;
using CtrfHub.Core.Validation;
using CtrfHub.Infrastructure.Auth;

namespace CtrfHub.Api.Endpoints;

public sealed record ValidateResponse(
    bool Valid,
    bool SpecValid,
    IReadOnlyList<ValidationIssue> Errors,
    IReadOnlyList<ValidationIssue> Warnings);

internal static class ToolEndpoints
{
    public static RouteGroupBuilder MapToolEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/tools").WithTags("Tools");

        g.MapPost("/validate", ValidateAsync)
            .RequireAuthorization(Policies.ReportsRead)
            .Accepts<JsonElement>("application/json")
            .WithSummary("Validate a CTRF document without storing it")
            .WithDescription("`valid`: the hub would accept it (lenient mode). `specValid`: it passes the official schema with no issues.");

        g.MapPost("/merge", MergeAsync)
            .RequireAuthorization(Policies.ReportsRead)
            .Accepts<JsonElement[]>("application/json", "multipart/form-data")
            .Produces(StatusCodes.Status200OK, contentType: "application/json")
            .WithSummary("Stateless merge: send CTRF files, get the merged CTRF document back (nothing is stored)");

        g.MapGet("/schema", () => Results.Text(CtrfValidator.SchemaText, "application/schema+json"))
            .AllowAnonymous()
            .WithSummary("The CTRF JSON schema this server validates against");

        return api;
    }

    private static async Task<IResult> ValidateAsync(HttpRequest request, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await request.Body.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        var lenient = CtrfDocumentReader.Read(bytes);
        var specValid = lenient.IsSuccess && lenient.Warnings.Count == 0;
        return Results.Ok(new ValidateResponse(lenient.IsSuccess, specValid, lenient.Errors, lenient.Warnings));
    }

    private static async Task<IResult> MergeAsync(
        HttpRequest request, string? strategy = null, bool dedupe = false, string? name = null,
        CancellationToken ct = default)
    {
        if (!QueryEnum.TryParse(strategy, MergeStrategy.Combine, out var mergeStrategy))
            return Problems.Validation("strategy must be 'combine' or 'rerun'.", []);

        var documents = new List<(string Name, byte[] Bytes)>();
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct);
            foreach (var file in form.Files)
            {
                using var ms = new MemoryStream();
                await file.CopyToAsync(ms, ct);
                documents.Add((file.FileName, ms.ToArray()));
            }
        }
        else
        {
            using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Problems.Validation("Send a JSON array of CTRF documents, or multipart files.", []);
            var i = 0;
            foreach (var el in doc.RootElement.EnumerateArray())
                documents.Add(($"[{i++}]", JsonSerializer.SerializeToUtf8Bytes(el)));
        }

        if (documents.Count < 2) return Problems.Validation("Send at least two CTRF documents.", []);

        var inputs = new List<MergeInput>();
        var errors = new List<ValidationIssue>();
        foreach (var (fileName, bytes) in documents)
        {
            var read = CtrfDocumentReader.Read(bytes);
            if (read.IsSuccess) inputs.Add(new MergeInput(read.Report!, fileName));
            else errors.AddRange(read.Errors.Select(e => e with { Path = $"{fileName}{e.Path}" }));
        }

        if (errors.Count > 0) return Problems.Validation("One or more documents are not valid CTRF.", errors);

        var result = CtrfMerger.Merge(inputs, new MergeOptions { Strategy = mergeStrategy, Dedupe = dedupe, ReportName = name });
        return Results.Bytes(CtrfJson.SerializeToUtf8(result.Report, indented: true), "application/json", "ctrf-merged.json");
    }
}
