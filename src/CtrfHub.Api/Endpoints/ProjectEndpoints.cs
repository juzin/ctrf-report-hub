using CtrfHub.Infrastructure.Auth;
using CtrfHub.Infrastructure.Services;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CtrfHub.Api.Endpoints;

public sealed record CreateProjectBody(string Slug, string? Name, bool StrictValidation = false);

public sealed record UpdateProjectBody(string? Name, bool? StrictValidation, int? RetentionDays);

internal static class ProjectEndpoints
{
    public static RouteGroupBuilder MapProjectEndpoints(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/projects").WithTags("Projects");

        g.MapGet("", async (ProjectService projects, CancellationToken ct) => TypedResults.Ok(await projects.ListAsync(ct)))
            .RequireAuthorization(Policies.ReportsRead)
            .WithSummary("List projects");

        g.MapPost("", async Task<Created<ProjectDto>> (CreateProjectBody body, ProjectService projects, CancellationToken ct) =>
            {
                var p = await projects.CreateAsync(body.Slug, body.Name, body.StrictValidation, ct);
                return TypedResults.Created($"/api/v1/projects/{p.Slug}", p);
            })
            .RequireAuthorization(Policies.ProjectsAdmin)
            .WithSummary("Create a project (projects are also created automatically on first upload)");

        g.MapGet("/{project}", async Task<Results<Ok<ProjectDto>, NotFound>> (string project, ProjectService projects, CancellationToken ct) =>
                await projects.GetAsync(project.ToLowerInvariant(), ct) is { } p ? TypedResults.Ok(p) : TypedResults.NotFound())
            .RequireAuthorization(Policies.ReportsRead)
            .WithSummary("Get a project");

        g.MapPatch("/{project}", async (string project, UpdateProjectBody body, ProjectService projects, CancellationToken ct) =>
                TypedResults.Ok(await projects.UpdateAsync(project.ToLowerInvariant(), body.Name, body.StrictValidation, body.RetentionDays, ct)))
            .RequireAuthorization(Policies.ProjectsAdmin)
            .WithSummary("Update project settings");

        g.MapDelete("/{project}", async (string project, ProjectService projects, CancellationToken ct) =>
            {
                await projects.DeleteAsync(project.ToLowerInvariant(), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.ProjectsAdmin)
            .WithSummary("Delete a project and all its reports");

        return api;
    }
}
