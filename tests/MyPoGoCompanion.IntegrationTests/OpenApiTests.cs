using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.Filters;
using MyPoGoCompanion.Data.Operations;
using MyPoGoCompanion.Data.Seed;

namespace MyPoGoCompanion.IntegrationTests;

/// <summary>
/// The OpenAPI document is the contract the generated clients are built from: the API serves exactly the committed
/// <c>api/openapi.json</c>, and what it really answers (status, content type, required fields) is what the document
/// says, for every operation.
/// </summary>
public sealed partial class OpenApiTests(PostgresFixture postgres)
{
    private const string Callback = ApiFactory.WebOrigin + "/auth/callback";
    private static readonly string _verifier = new('v', 64);
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string CommittedDocumentPath
    {
        get
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "MyPoGoCompanion.slnx")))
                {
                    return Path.Combine(directory.FullName, "api", "openapi.json");
                }
            }

            throw new InvalidOperationException("The repository root (MyPoGoCompanion.slnx) wasn't found.");
        }
    }

    private static JsonObject Committed => JsonNode.Parse(File.ReadAllText(CommittedDocumentPath))!.AsObject();

    [Fact]
    public async Task ServedDocument_IsTheCommittedOne()
    {
        await using var api = new ApiFactory(postgres.ConnectionString);
        using var client = api.CreateClient();

        var served = await client.GetStringAsync(new Uri("/openapi/v1.json", UriKind.Relative), Ct);

        // A difference means api/openapi.json is out of date: build the API in Debug (docs/API.md) and commit it.
        Assert.Equal(Normalize(await File.ReadAllTextAsync(CommittedDocumentPath, Ct)), Normalize(served));
    }

    [Fact]
    public void Document_EveryRequestAndResponseObjectHasAnExample()
    {
        var schemas = Committed["components"]!["schemas"]!.AsObject();

        var withoutExample = schemas
            .Where(schema => schema.Value!["type"]?.ToString() == "object" && schema.Value["examples"] is null)
            .Select(schema => schema.Key);

        Assert.Empty(withoutExample);
    }

    [Fact]
    public void Document_SignedInOperationsAskForTheTokenAndDocument401()
    {
        foreach (var (path, method, operation) in Operations(Committed))
        {
            var signedIn = operation["security"] is not null;
            var responses = operation["responses"]!.AsObject();
            if (signedIn)
            {
                Assert.True(responses.ContainsKey("401"), $"{method} {path} needs a token but doesn't document 401");
            }
            else
            {
                Assert.False(responses.ContainsKey("403"), $"{method} {path} is open to everyone but documents 403");
            }
        }

        var me = Committed["paths"]!["/me"]!["get"]!;
        Assert.Equal("Bearer", me["security"]![0]!.AsObject().Single().Key);
        Assert.Equal("http", Committed["components"]!["securitySchemes"]!["Bearer"]!["type"]!.ToString());
        Assert.Null(Committed["paths"]!["/health"]!["get"]!["security"]);
    }

    [Fact]
    public void Document_HasNoServerAddress_AndHidesTheLivenessProbe()
    {
        // The same document everywhere (local, QA, prod): clients set the API's address themselves.
        Assert.Null(Committed["servers"]);
        Assert.False(Committed["paths"]!.AsObject().ContainsKey("/health/live"));
    }

    [Fact]
    public async Task RealResponses_MatchTheDocument_ForEveryOperation()
    {
        var database = await postgres.CreateDatabaseAsync(Ct);
        var google = new FakeGoogle()
            .Add("owner-code", ApiFactory.SuperAdminEmail, "Diogo")
            .Add("misty-code", "misty@example.test", "Misty");
        var azure = new FakeImportStarter();
        await using var api = new ApiFactory(database, google, importStarter: azure);
        await using var notConfigured = new ApiFactory(database, signInConfigured: false);
        await using var noRunNow = new ApiFactory(database, google);
        using var client = api.CreateClient();
        using var withoutSignIn = notConfigured.CreateClient();
        using var withoutRunNow = noRunNow.CreateClient();
        var document = Committed;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        async Task<HttpResponseMessage> Call(HttpClient http, HttpMethod method, string path, object? body = null, string? token = null)
        {
            using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative))
            {
                Content = body switch
                {
                    null => null,
                    HttpContent content => content,
                    _ => JsonContent.Create(body, options: _json),
                },
            };
            if (token is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            var response = await http.SendAsync(request, Ct);
            seen.Add(await AssertMatchesDocumentAsync(document, method, path, response));
            return response;
        }

        // Sign-in
        await Call(client, HttpMethod.Get, "/auth/google/client");
        await Call(withoutSignIn, HttpMethod.Get, "/auth/google/client");
        await Call(withoutSignIn, HttpMethod.Post, "/auth/google", new { code = "owner-code", codeVerifier = _verifier, redirectUri = Callback });
        await Call(client, HttpMethod.Post, "/auth/google", new { code = "unknown", codeVerifier = _verifier, redirectUri = Callback });
        var owner = await ReadSessionAsync(await Call(client, HttpMethod.Post, "/auth/google",
            new { code = "owner-code", codeVerifier = _verifier, redirectUri = Callback, language = "pt-PT" }));
        var misty = await ReadSessionAsync(await Call(client, HttpMethod.Post, "/auth/google",
            new { code = "misty-code", codeVerifier = _verifier, redirectUri = Callback }));
        await Call(client, HttpMethod.Post, "/auth/refresh", new { refreshToken = "not-a-token" });
        misty = await ReadSessionAsync(await Call(client, HttpMethod.Post, "/auth/refresh", new { refreshToken = misty.RefreshToken }));

        // Account
        await Call(client, HttpMethod.Get, "/me");
        await Call(client, HttpMethod.Get, "/me", token: misty.AccessToken);
        await Call(client, HttpMethod.Put, "/me/language", new { language = "pt-PT" });
        await Call(client, HttpMethod.Put, "/me/language", new { language = "fr" }, misty.AccessToken);
        await Call(client, HttpMethod.Put, "/me/language", new { language = "pt-PT" }, misty.AccessToken);

        // Collection import contract
        const string imports = "/collection/imports";
        using var csv = new StringContent("Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min\nGible,,443,100,15,15,15,5",
            System.Text.Encoding.UTF8, "text/csv");
        using var accepted = await Call(client, HttpMethod.Post, imports, csv, misty.AccessToken);
        var importPath = accepted.Headers.Location!.OriginalString;
        using var previewCsv = new StringContent("Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min\nGible,,443,100,15,15,15,5",
            System.Text.Encoding.UTF8, "text/csv");
        await Call(client, HttpMethod.Post, $"{imports}/replacement", previewCsv, owner.AccessToken);
        using var confirmationCsv = new StringContent("Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min\nGible,,443,100,15,15,15,5",
            System.Text.Encoding.UTF8, "text/csv");
        await Call(client, HttpMethod.Post, $"{importPath}/replace", confirmationCsv, owner.AccessToken);
        await Call(client, HttpMethod.Get, $"{importPath}/changes", token: owner.AccessToken);
        using var retryCsv = new StringContent("Name,Form,Pokemon Number,CP,Atk IV,Def IV,Sta IV,Level Min\nGible,,443,100,15,15,15,5",
            System.Text.Encoding.UTF8, "text/csv");
        await Call(client, HttpMethod.Post, $"{importPath}/retry", retryCsv, owner.AccessToken);
        await Call(client, HttpMethod.Get, importPath, token: misty.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, (await Call(client, HttpMethod.Get, importPath, token: owner.AccessToken)).StatusCode);
        var latest = await Call(client, HttpMethod.Get, $"{imports}/latest", token: misty.AccessToken);
        var report = await latest.Content.ReadFromJsonAsync<ImportReportResponse>(_json, Ct);
        Assert.Equal($"{imports}/{report!.Id}", importPath);

        await Call(client, HttpMethod.Get, "/collection", token: owner.AccessToken);
        await Call(client, HttpMethod.Get, $"/collection/{Guid.NewGuid()}", token: owner.AccessToken);

        // Saved filters
        const string savedFilters = "/saved-filters";
        var saveRequest = new SaveFilterRequest("My Gible search", "+gible&!shiny");
        await Call(client, HttpMethod.Get, savedFilters);
        await Call(client, HttpMethod.Post, savedFilters, saveRequest);
        await Call(client, HttpMethod.Post, savedFilters, saveRequest with { Name = " " }, misty.AccessToken);
        using var created = await Call(client, HttpMethod.Post, savedFilters, saveRequest, misty.AccessToken);
        var saved = (await created.Content.ReadFromJsonAsync<SavedFilterResponse>(_json, Ct))!;
        var savedPath = $"{savedFilters}/{saved.Id}";
        await Call(client, HttpMethod.Get, savedFilters, token: misty.AccessToken);
        await Call(client, HttpMethod.Get, savedPath, token: misty.AccessToken);
        await Call(client, HttpMethod.Get, savedPath, token: owner.AccessToken);
        await Call(client, HttpMethod.Put, $"{savedPath}/name", new NameFilterRequest("Renamed"), misty.AccessToken);
        await Call(client, HttpMethod.Post, $"{savedPath}/duplicate", new NameFilterRequest("Copied"), misty.AccessToken);
        await Call(client, HttpMethod.Delete, savedPath, token: misty.AccessToken);

        // Admin
        const string budget = "/admin/ai/budget";
        await Call(client, HttpMethod.Get, budget);
        await Call(client, HttpMethod.Get, budget, token: misty.AccessToken);
        await Call(client, HttpMethod.Get, budget, token: owner.AccessToken);
        await Call(client, HttpMethod.Get, "/admin/users");
        await Call(client, HttpMethod.Get, "/admin/users", token: misty.AccessToken);
        await Call(client, HttpMethod.Get, "/admin/users?search=mis&limit=5", token: owner.AccessToken);
        await Call(client, HttpMethod.Put, $"/admin/users/{Guid.NewGuid()}/role", new { role = "Admin" }, owner.AccessToken);
        await Call(client, HttpMethod.Put, $"/admin/users/{misty.User.Id}/role", new { role = "Nope" }, owner.AccessToken);
        await Call(client, HttpMethod.Put, $"/admin/users/{misty.User.Id}/role", new { role = "Admin" }, owner.AccessToken);

        // Run now (the daily import)
        const string runNow = "/admin/jobs/daily-import/run";
        await Call(client, HttpMethod.Post, runNow, new { publishMissing = false });
        await Call(client, HttpMethod.Post, runNow, new { publishMissing = true }, misty.AccessToken); // only the super admin
        await Call(withoutRunNow, HttpMethod.Post, runNow, new { publishMissing = false }, owner.AccessToken);
        azure.FailWith = "Couldn't start the job: Azure answered 500 Internal Server Error.";
        await Call(client, HttpMethod.Post, runNow, new { publishMissing = false }, owner.AccessToken);
        await Call(client, HttpMethod.Post, runNow, new { publishMissing = true }, owner.AccessToken);
        await using (var db = PostgresFixture.CreateContext(database))
        {
            db.JobRuns.Add(new JobRun { Job = JobKind.DailyImport, Status = JobStatus.Running, StartedAt = DateTimeOffset.UtcNow.AddMinutes(-2) });
            await db.SaveChangesAsync(Ct);
        }

        await Call(client, HttpMethod.Post, runNow, new { publishMissing = false }, misty.AccessToken);

        // Health and data freshness, then signing out
        await Call(client, HttpMethod.Get, "/health");
        await Call(client, HttpMethod.Get, "/freshness");

        // The Pokédex, and the same again with its ETag (304, no body)
        var pokedex = await Call(client, HttpMethod.Get, "/pokedex");
        using (var unchanged = new HttpRequestMessage(HttpMethod.Get, new Uri("/pokedex", UriKind.Relative)))
        {
            unchanged.Headers.IfNoneMatch.Add(pokedex.Headers.ETag!);
            seen.Add(await AssertMatchesDocumentAsync(document, HttpMethod.Get, "/pokedex", await client.SendAsync(unchanged, Ct)));
        }

        // A Pokémon page: found (in a database with the development sample), unchanged with its ETag, and not found
        var seeded = await postgres.CreateDatabaseAsync(Ct);
        Guid eventId;
        await using (var db = PostgresFixture.CreateContext(seeded))
        {
            await DevSeed.SeedAsync(db, DateTimeOffset.UtcNow, Ct);
            eventId = await db.Events.Where(e => e.Key == "event/community-day-gible-2026-11").Select(e => e.Id).SingleAsync(Ct);
        }

        await using var withSample = new ApiFactory(seeded);
        using var sampleClient = withSample.CreateClient();
        await Call(sampleClient, HttpMethod.Get, "/raids?timeZone=Europe%2FLisbon");
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/gengar_mega");
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/gengar_mega?fast=invalid");
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/does-not-exist");
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/gengar_mega/owned");
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/gengar_mega/owned", token: owner.AccessToken);
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/gengar_mega/owned?charged=invalid", token: owner.AccessToken);
        await Call(sampleClient, HttpMethod.Get, "/raids/bosses/does-not-exist/owned", token: owner.AccessToken);
        await Call(sampleClient, HttpMethod.Get, "/max-battles");
        await Call(sampleClient, HttpMethod.Get, "/events?days=14");
        await Call(sampleClient, HttpMethod.Get, "/events?days=0");
        await Call(sampleClient, HttpMethod.Get, $"/events/{eventId}");
        await Call(sampleClient, HttpMethod.Get, $"/events/{eventId}?timeZone=invalid");
        await Call(sampleClient, HttpMethod.Get, $"/events/{Guid.Empty}");
        await Call(sampleClient, HttpMethod.Get, $"/events/{eventId}/copies");
        await Call(sampleClient, HttpMethod.Get, $"/events/{eventId}/copies", token: owner.AccessToken);
        await Call(sampleClient, HttpMethod.Get, $"/events/{Guid.Empty}/copies", token: owner.AccessToken);
        await Call(sampleClient, HttpMethod.Get, "/eggs");
        await Call(sampleClient, HttpMethod.Get, "/research");

        var moves = await Call(sampleClient, HttpMethod.Get, "/moves");
        using (var unchanged = new HttpRequestMessage(HttpMethod.Get, new Uri("/moves", UriKind.Relative)))
        {
            unchanged.Headers.IfNoneMatch.Add(moves.Headers.ETag!);
            seen.Add(await AssertMatchesDocumentAsync(document, HttpMethod.Get, "/moves", await sampleClient.SendAsync(unchanged, Ct)));
        }

        var earthPower = await Call(sampleClient, HttpMethod.Get, "/moves/earth-power");
        using (var unchanged = new HttpRequestMessage(HttpMethod.Get, new Uri("/moves/earth-power", UriKind.Relative)))
        {
            unchanged.Headers.IfNoneMatch.Add(earthPower.Headers.ETag!);
            seen.Add(await AssertMatchesDocumentAsync(document, HttpMethod.Get, "/moves/earth-power", await sampleClient.SendAsync(unchanged, Ct)));
        }

        await Call(sampleClient, HttpMethod.Get, "/moves/does-not-exist");
        await Call(sampleClient, HttpMethod.Get, "/keeper-filters");
        await Call(sampleClient, HttpMethod.Post, "/filter-search/check", new { expression = "+gible&!shiny" });

        var garchomp = await Call(sampleClient, HttpMethod.Get, "/pokedex/445");
        using (var unchanged = new HttpRequestMessage(HttpMethod.Get, new Uri("/pokedex/445", UriKind.Relative)))
        {
            unchanged.Headers.IfNoneMatch.Add(garchomp.Headers.ETag!);
            seen.Add(await AssertMatchesDocumentAsync(document, HttpMethod.Get, "/pokedex/445", await sampleClient.SendAsync(unchanged, Ct)));
        }

        await Call(sampleClient, HttpMethod.Get, "/pokedex/9999");

        // Web app error reports
        await Call(client, HttpMethod.Post, "/client-errors",
            new { reference = "7f3a2c91", kind = "Screen", message = "Boom", stack = "at X", path = "/pokedex", appVersion = "test" });
        await Call(client, HttpMethod.Post, "/client-errors",
            new { reference = (string?)null, kind = (string?)null, message = "", stack = (string?)null, path = (string?)null, appVersion = (string?)null });
        await Call(client, HttpMethod.Post, "/auth/sign-out-everywhere");
        await Call(client, HttpMethod.Post, "/auth/sign-out-everywhere", token: owner.AccessToken);
        await Call(client, HttpMethod.Post, "/auth/sign-out", new { refreshToken = misty.RefreshToken });

        // A new endpoint needs a line here, so its real answers are checked against the document too.
        var operations = Operations(document).Select(o => $"{o.Method} {o.Path}").ToHashSet(StringComparer.Ordinal);
        Assert.Empty(operations.Except(seen.Select(s => s[..s.LastIndexOf(' ')])));
    }

    [Fact]
    public async Task TooManySignInRequests_Return429AsTheDocumentSays()
    {
        await using var api = new ApiFactory(postgres.ConnectionString);
        using var client = api.CreateClient();
        HttpResponseMessage response;
        do
        {
            response = await client.GetAsync(new Uri("/auth/google/client", UriKind.Relative), Ct);
        }
        while (response.StatusCode != HttpStatusCode.TooManyRequests);

        await AssertMatchesDocumentAsync(Committed, HttpMethod.Get, "/auth/google/client", response);
    }

    [Fact]
    public async Task DocsPage_OnlyWhereSwitchedOn()
    {
        await using var on = new ApiFactory(postgres.ConnectionString, settings: new Dictionary<string, string?> { ["ApiDocs:Enabled"] = "true" });
        await using var off = new ApiFactory(postgres.ConnectionString);
        using var onClient = on.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var offClient = off.CreateClient();

        // Swagger UI: /docs sends the browser on to /docs/index.html, which reads /openapi/v1.json.
        var start = await onClient.GetAsync(new Uri("/docs", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.MovedPermanently, start.StatusCode);
        var page = await onClient.GetAsync(new Uri("/docs/index.html", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        Assert.Contains("<title>MyPoGoCompanion API</title>", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        var settings = await onClient.GetStringAsync(new Uri("/docs/index.js", UriKind.Relative), Ct);
        Assert.Contains("/openapi/v1.json", settings, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.NotFound, (await offClient.GetAsync(new Uri("/docs/index.html", UriKind.Relative), Ct)).StatusCode);
        // The document itself is served everywhere (the smoke test checks it on prod).
        Assert.Equal(HttpStatusCode.OK, (await offClient.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Ct)).StatusCode);
    }

    private static async Task<SessionResponse> ReadSessionAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<SessionResponse>(_json, Ct))!;
    }

    /// <summary>
    /// The status is documented for this operation, the content type is the documented one (or there's no body when
    /// none is documented), and a JSON body has every property the schema requires. Returns "METHOD /path status".
    /// </summary>
    private static async Task<string> AssertMatchesDocumentAsync(JsonObject document, HttpMethod method, string path, HttpResponseMessage response)
    {
        var bare = path.Split('?')[0];
        var exact = document["paths"]![bare]?[method.Method.ToLowerInvariant()] is not null;
        var (template, operation) = Operations(document)
            .Where(o => string.Equals(o.Method, method.Method, StringComparison.OrdinalIgnoreCase)
                && (exact ? o.Path == bare : TemplateMatches(o.Path, bare)))
            .Select(o => (o.Path, o.Operation))
            .SingleOrDefault();
        Assert.True(operation is not null, $"{method} {bare} isn't in the OpenAPI document");

        var status = ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var documented = operation["responses"]![status];
        Assert.True(documented is not null, $"{method} {template} answered {status}, which the document doesn't list");

        var body = await response.Content.ReadAsStringAsync(Ct);
        if (documented["content"] is not JsonObject content)
        {
            Assert.True(body.Length == 0, $"{method} {template} {status}: the document says no body, the API sent {body}");
        }
        else
        {
            var (mediaType, media) = content.Single();
            Assert.Equal(mediaType, response.Content.Headers.ContentType?.MediaType);
            AssertHasRequired(document, media!["schema"]!, JsonNode.Parse(body), $"{method} {template} {status}");
        }

        return $"{method.Method.ToUpperInvariant()} {template} {status}";
    }

    private static void AssertHasRequired(JsonObject document, JsonNode schema, JsonNode? value, string where)
    {
        if (schema["$ref"]?.ToString() is { } reference)
        {
            schema = document["components"]!["schemas"]![reference.Split('/')[^1]]!;
        }

        if (schema["items"] is { } items && value is JsonArray array)
        {
            foreach (var item in array)
            {
                AssertHasRequired(document, items, item, where);
            }

            return;
        }

        foreach (var name in schema["required"]?.AsArray().Select(n => n!.ToString()) ?? [])
        {
            Assert.True(value is JsonObject o && o.ContainsKey(name), $"{where}: the response lacks the required \"{name}\"");
        }
    }

    private static IEnumerable<(string Path, string Method, JsonObject Operation)> Operations(JsonObject document) =>
        document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject()
            .Select(method => (path.Key, method.Key.ToUpperInvariant(), method.Value!.AsObject())));

    private static bool TemplateMatches(string template, string path) =>
        Regex.IsMatch(path, "^" + ParameterPattern().Replace(Regex.Escape(template).Replace("\\{", "{", StringComparison.Ordinal), "[^/]+") + "$");

    private static string Normalize(string text) => text.ReplaceLineEndings("\n").TrimEnd();

    [GeneratedRegex(@"\{[^}/]+\}")]
    private static partial Regex ParameterPattern();
}
