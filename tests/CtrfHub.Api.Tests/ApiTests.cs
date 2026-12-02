using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CtrfHub.Api.Tests;

public class ApiTests(HubFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewProject() => "p-" + Guid.NewGuid().ToString("N")[..10];

    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    private static ByteArrayContent Json(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return content;
    }

    private async Task<JsonElement> UploadAsync(string project, string fixture, HttpStatusCode expected = HttpStatusCode.Created)
    {
        var res = await _client.PostAsync($"/api/v1/projects/{project}/reports?label=ci", Json(Fixture(fixture)), Ct);
        Assert.Equal(expected, res.StatusCode);
        return await res.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    [Fact]
    public async Task Upload_creates_report_and_identical_reupload_returns_existing()
    {
        var project = NewProject();
        var first = await UploadAsync(project, "comprehensive.json");
        Assert.Equal("created", first.GetProperty("status").GetString());
        Assert.Equal(3, first.GetProperty("summary").GetProperty("tests").GetInt32());
        Assert.Contains($"/p/{project}/r/", first.GetProperty("webUrl").GetString());

        var again = await UploadAsync(project, "comprehensive.json", HttpStatusCode.OK);
        Assert.Equal("existing", again.GetProperty("status").GetString());
        Assert.Equal(first.GetProperty("id").GetGuid(), again.GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Bearer_header_is_accepted_and_ignored()
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/projects/{NewProject()}/reports") { Content = Json(Fixture("minimal.json")) };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "future-token");
        var res = await _client.SendAsync(req, Ct);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
    }

    [Fact]
    public async Task Gzip_body_is_accepted()
    {
        using var ms = new MemoryStream();
        await using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            await gz.WriteAsync(Fixture("with-retries.json"), Ct);
        var content = Json(ms.ToArray());
        content.Headers.ContentEncoding.Add("gzip");

        var res = await _client.PostAsync($"/api/v1/projects/{NewProject()}/reports", content, Ct);

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
    }

    [Fact]
    public async Task Invalid_document_returns_problem_details_with_pointers()
    {
        var res = await _client.PostAsync($"/api/v1/projects/{NewProject()}/reports",
            Json("""{"reportFormat":"CTRF","results":{"tool":{"name":"x"},"summary":{}}}"""u8.ToArray()), Ct);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Contains(body.GetProperty("errors").EnumerateArray(), e => e.GetProperty("pointer").GetString() == "/results/tests");
    }

    [Fact]
    public async Task Unknown_fields_are_warnings_but_strict_project_rejects_them()
    {
        var node = JsonNode.Parse(Fixture("minimal.json"))!;
        node["results"]!["tests"]![0]!["vendor"] = true;
        var bytes = Encoding.UTF8.GetBytes(node.ToJsonString());

        var lenient = await _client.PostAsync($"/api/v1/projects/{NewProject()}/reports", Json(bytes), Ct);
        Assert.Equal(HttpStatusCode.Created, lenient.StatusCode);
        var body = await lenient.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.NotEmpty(body.GetProperty("warnings").EnumerateArray());

        var strict = NewProject();
        var create = await _client.PostAsJsonAsync("/api/v1/projects", new { slug = strict, strictValidation = true }, Ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var rejected = await _client.PostAsync($"/api/v1/projects/{strict}/reports", Json(bytes), Ct);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
    }

    [Fact]
    public async Task Report_detail_tests_and_original_download()
    {
        var project = NewProject();
        var id = (await UploadAsync(project, "comprehensive.json")).GetProperty("id").GetGuid();

        var detail = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/{id}", Ct);
        Assert.Equal("run-2025-11-24-pr-123", detail.GetProperty("report").GetProperty("runId").GetString());
        Assert.Equal(["ci"], detail.GetProperty("report").GetProperty("labels").EnumerateArray().Select(l => l.GetString()));

        var failed = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/{id}/tests?status=failed", Ct);
        var failedTest = Assert.Single(failed.GetProperty("items").EnumerateArray());
        Assert.Equal("failed", failedTest.GetProperty("status").GetString());

        var full = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/{id}/tests/{failedTest.GetProperty("id").GetInt64()}", Ct);
        Assert.Equal(failedTest.GetProperty("name").GetString(), full.GetProperty("ctrf").GetProperty("name").GetString());

        var paged = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/{id}/tests?sort=position&limit=2", Ct);
        Assert.Equal(2, paged.GetProperty("items").GetArrayLength());
        var cursor = paged.GetProperty("nextCursor").GetString();
        var next = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/{id}/tests?limit=2&cursor={cursor}", Ct);
        Assert.Equal(1, next.GetProperty("items").GetArrayLength());

        var original = await _client.GetByteArrayAsync($"/api/v1/reports/{id}/ctrf", Ct);
        Assert.Equal(Fixture("comprehensive.json"), original);
    }

    [Fact]
    public async Task Merge_preview_and_create_with_rerun_strategy()
    {
        var project = NewProject();
        var a = (await UploadAsync(project, "coordinated-retry-initial.json")).GetProperty("id").GetGuid();
        var b = (await UploadAsync(project, "coordinated-retry-rerun.json")).GetProperty("id").GetGuid();
        var body = new { reportIds = new[] { a, b }, strategy = "rerun", name = "Nightly (with reruns)" };

        var preview = await (await _client.PostAsJsonAsync($"/api/v1/projects/{project}/merges/preview", body, Ct))
            .Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(2, preview.GetProperty("summary").GetProperty("passed").GetInt32());
        Assert.Equal(1, preview.GetProperty("summary").GetProperty("flaky").GetInt32());

        var created = await _client.PostAsJsonAsync($"/api/v1/projects/{project}/merges", body, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var merged = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("report").GetProperty("id").GetGuid();

        var detail = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/reports/{merged}", Ct);
        Assert.Equal("merge", detail.GetProperty("report").GetProperty("source").GetString());
        Assert.Equal("Nightly (with reruns)", detail.GetProperty("report").GetProperty("name").GetString());
        Assert.Equal(2, detail.GetProperty("sources").GetArrayLength());

        var doc = JsonNode.Parse(await _client.GetByteArrayAsync($"/api/v1/reports/{merged}/ctrf", Ct))!;
        Assert.Equal(2, doc["provenance"]!["inputs"]!.AsArray().Count);

        var validate = await _client.PostAsync("/api/v1/tools/validate", Json(Encoding.UTF8.GetBytes(doc.ToJsonString())), Ct);
        Assert.True((await validate.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("specValid").GetBoolean());

        // Deleting a source keeps the merged report.
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/v1/reports/{a}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/v1/reports/{a}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"/api/v1/reports/{merged}/ctrf", Ct)).StatusCode);
    }

    [Fact]
    public async Task Multipart_upload_can_merge_on_upload()
    {
        var project = NewProject();
        using var form = new MultipartFormDataContent
        {
            { Json(Fixture("coordinated-retry-initial.json")), "files", "shard-1.json" },
            { Json(Fixture("coordinated-retry-rerun.json")), "files", "shard-2.json" },
        };

        var res = await _client.PostAsync($"/api/v1/projects/{project}/reports?merge=true&strategy=rerun", form, Ct);

        Assert.Equal(HttpStatusCode.MultiStatus, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(2, body.GetProperty("files").GetArrayLength());
        Assert.Equal(2, body.GetProperty("merged").GetProperty("summary").GetProperty("tests").GetInt32());

        var list = await _client.GetFromJsonAsync<JsonElement>($"/api/v1/projects/{project}/reports", Ct);
        Assert.Equal(3, list.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task Stateless_merge_tool_returns_document()
    {
        var array = $"[{Encoding.UTF8.GetString(Fixture("minimal.json"))},{Encoding.UTF8.GetString(Fixture("with-retries.json"))}]";
        var res = await _client.PostAsync("/api/v1/tools/merge", Json(Encoding.UTF8.GetBytes(array)), Ct);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var doc = await res.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(3, doc.GetProperty("results").GetProperty("summary").GetProperty("tests").GetInt32());
    }

    [Fact]
    public async Task Projects_openapi_health_and_ui_are_served()
    {
        var project = NewProject();
        await UploadAsync(project, "minimal.json");

        var projects = await _client.GetFromJsonAsync<JsonElement>("/api/v1/projects", Ct);
        Assert.Contains(projects.EnumerateArray(), p => p.GetProperty("slug").GetString() == project);

        var openApi = await _client.GetFromJsonAsync<JsonElement>("/api/v1/openapi.json", Ct);
        Assert.True(openApi.GetProperty("paths").TryGetProperty("/api/v1/projects/{project}/reports", out _));

        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/healthz", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/docs", Ct)).StatusCode);

        var home = await _client.GetStringAsync("/", Ct);
        Assert.Contains("CTRF Report Hub", home);
        Assert.Contains(project, await _client.GetStringAsync($"/p/{project}", Ct));
    }
}
