using System.Text.Json.Serialization;
using CtrfHub.Api;
using CtrfHub.Api.Auth;
using CtrfHub.Api.Endpoints;
using CtrfHub.Infrastructure;
using CtrfHub.Infrastructure.Data;
using CtrfHub.Infrastructure.Services;
using CtrfHub.Web;
using CtrfHub.Web.Components;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// Upload size: MAX_UPLOAD_MB (default 100) applies to raw bodies, decompressed gzip bodies and multipart forms.
var maxUploadBytes = config.GetValue("MAX_UPLOAD_MB", 100L) * 1024 * 1024;
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = maxUploadBytes);
builder.Services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = maxUploadBytes);
builder.Services.AddRequestDecompression();

builder.Services.AddCtrfHubInfrastructure(config);
builder.Services.AddCtrfHubAuth(config);
builder.Services.AddCtrfHubWeb(maxUploadBytes);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.CamelCase));
});
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi("v1", o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "CTRF Report Hub API";
    doc.Info.Description = "Store, browse and merge CTRF test reports. CI uploads go to POST /api/v1/projects/{project}/reports.";
    return Task.CompletedTask;
}));
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost;
    // Typically deployed behind the operator's own reverse proxy on a private network.
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

var app = builder.Build();

app.UseForwardedHeaders();
if (config["PATH_BASE"] is { Length: > 0 } pathBase) app.UsePathBase(pathBase);

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var (status, title) = error switch
    {
        ServiceException se => (se.StatusCode, se.Message),
        BadHttpRequestException bad => (bad.StatusCode, bad.Message),
        _ => (500, "An unexpected error occurred."),
    };
    context.Response.StatusCode = status;
    await Results.Problem(statusCode: status, title: title).ExecuteAsync(context);
}));

app.UseRequestDecompression();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

var api = app.MapGroup("/api/v1").DisableAntiforgery();
api.MapProjectEndpoints();
api.MapReportEndpoints();
api.MapToolEndpoints();

app.MapOpenApi("/api/{documentName}/openapi.json").AllowAnonymous();
app.MapScalarApiReference("/api/docs", o =>
{
    o.WithTitle("CTRF Report Hub API")
        .WithOpenApiRoutePattern("/api/{documentName}/openapi.json");
    // Self-hosted docs: no Scalar toolbar (Share, Generate SDK, Deploy), AI chat, hosted client, telemetry or "Powered by" link.
    o.ShowDeveloperTools = DeveloperToolsVisibility.Never;
    o.Agent = new ScalarAgentOptions { Disabled = true };
    o.Telemetry = false;
    o.DotNetFlag = false;
    o.HideClientButton = true; // "Open API Client" opens client.scalar.com
    o.CustomCss = "a[href^='https://scalar.com'] { display: none !important; }";
}).AllowAnonymous();
app.MapHealthChecks("/healthz").AllowAnonymous();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

if (config.GetValue("MIGRATE_ON_START", true))
    await app.Services.MigrateDatabaseAsync();

app.Run();

public partial class Program;
