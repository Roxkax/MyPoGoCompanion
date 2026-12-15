using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Data.GameData;
using MyPoGoCompanion.Data.Users;

namespace MyPoGoCompanion.IntegrationTests;

public sealed class CollectionImportRecoveryTests(PostgresFixture postgres)
{
    private const string Imports = "/collection/imports";
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RecoversAnExistingPartialReportOnceAndPreservesSavedCopies()
    {
        var database = await postgres.CreateDatabaseAsync(Ct);
        var google = new FakeGoogle().Add("trainer-code", "retry@example.test", "Retry");
        await using var api = new ApiFactory(database, google);
        using var client = api.CreateClient();
        using var signIn = await client.PostAsJsonAsync("/auth/google", new
        {
            code = "trainer-code",
            codeVerifier = new string('v', 64),
            redirectUri = ApiFactory.WebOrigin + "/auth/callback",
        }, Ct);
        signIn.EnsureSuccessStatusCode();
        var session = (await signIn.Content.ReadFromJsonAsync<SessionResponse>(_json, Ct))!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);

        await using var db = PostgresFixture.CreateContext(database);
        var type = new PokemonType { Id = "normal", NameEn = "Normal", NamePt = "Normal", SortOrder = 1 };
        db.Add(type);
        var family = new Family { Id = "recovery-fixture" };
        db.Add(family);
        foreach (var (dex, name, id, formName) in new[]
        {
            (443, "Gible", "gible", "Gible"),
            (888, "Zacian", "zacian_hero", "Zacian (Hero)"),
            (477, "Dusknoir", "dusknoir", "Dusknoir"),
        })
        {
            db.Add(new Species { Dex = dex, NameEn = name, Generation = 4, Family = family, FamilyId = family.Id });
            db.Add(new Form
            {
                Dex = dex,
                Id = id,
                NameEn = formName,
                Type1Id = type.Id,
                Attack = 100,
                Defense = 100,
                Stamina = 100,
                IsDefault = true,
                Released = true,
            });
        }

        db.AddRange(Move("ASTONISH", "Astonish", MoveKind.Fast), Move("DYNAMIC_PUNCH", "Dynamic Punch", MoveKind.Charged),
            Move("DYNAMIC_PUNCH_PLUS", "Dynamic Punch+", MoveKind.Charged), Move("SHADOW_PUNCH", "Shadow Punch", MoveKind.Charged));

        // The deployed version saved two identical copies and the two skipped rows without recording a file digest.
        var original = new CollectionImport
        {
            UserId = session.User.Id,
            UploadedAt = DateTimeOffset.UtcNow.AddDays(-1),
            FinishedAt = DateTimeOffset.UtcNow.AddDays(-1),
            Status = ImportStatus.Done,
            RowCount = 4,
            ImportedCount = 2,
            UnrecognisedCount = 2,
        };
        original.UnrecognisedRows.AddRange([
            new UnrecognisedRow { RowNumber = 3, Name = "Zacian", Form = "Hero", Cp = 2200, Reason = "UnknownForm" },
            new UnrecognisedRow { RowNumber = 4, Name = "Dusknoir", Cp = 1100, Reason = "UnknownMove" },
        ]);
        var copies = Enumerable.Range(0, 2).Select(_ => new CollectionPokemon
        {
            UserId = session.User.Id,
            ImportId = original.Id,
            FormId = "gible",
            Cp = 100,
            Level = 5,
            AttackIv = 15,
            DefenseIv = 15,
            StaminaIv = 15,
        }).ToArray();
        db.Add(original);
        db.AddRange(copies);
        await db.SaveChangesAsync(Ct);

        var retryPath = $"{Imports}/{original.Id}/retry";
        var csv = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "partial-retry.csv"), Ct);
        using var forbiddenReplacement = await Upload(client, Imports, csv);
        Assert.Equal(HttpStatusCode.Conflict, forbiddenReplacement.StatusCode);

        using var wrong = await Upload(client, retryPath, csv.Replace("Gible,,443,100", "Gible,,443,101", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Accepted, wrong.StatusCode);
        var rejected = await WaitForReportAsync(client, wrong.Headers.Location!);
        Assert.Equal((ImportStatus.Failed, "sourceMismatch"), (rejected.Status, rejected.Error));
        Assert.Equal(original.Id, (await client.GetFromJsonAsync<ImportReportResponse>($"{Imports}/latest", _json, Ct))!.Id);
        Assert.Equal(2, await db.CollectionPokemon.CountAsync(Ct));

        var simultaneous = await Task.WhenAll(Upload(client, retryPath, csv), Upload(client, retryPath, csv));
        using var accepted = Assert.Single(simultaneous, result => result.StatusCode == HttpStatusCode.Accepted);
        using var conflict = Assert.Single(simultaneous, result => result.StatusCode == HttpStatusCode.Conflict);
        var completed = await WaitForReportAsync(client, accepted.Headers.Location!);
        Assert.Equal((ImportStatus.Done, 4, 0, original.Id), (completed.Status, completed.ImportedCount, completed.UnrecognisedCount, completed.RetryOfId));
        using var repeated = await Upload(client, retryPath, csv);
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);

        var stored = await db.CollectionPokemon.AsNoTracking().ToListAsync(Ct);
        Assert.Equal(4, stored.Count);
        Assert.Equal(copies.Select(copy => copy.Id).Order(), stored.Where(copy => copy.FormId == "gible").Select(copy => copy.Id).Order());
        Assert.Single(stored, copy => copy.FormId == "zacian_hero" && copy.ImportId == completed.Id);
        Assert.Equal("DYNAMIC_PUNCH", Assert.Single(stored, copy => copy.FormId == "dusknoir").ChargedMove1Id);
        var history = (await client.GetFromJsonAsync<ImportReportResponse>($"{Imports}/{original.Id}", _json, Ct))!;
        Assert.Equal(2, history.ImportedCount);
        Assert.Equal(2, history.UnrecognisedRows.Count);
    }

    private static Move Move(string id, string name, MoveKind kind) =>
        new() { Id = id, NameEn = name, Kind = kind, TypeId = "normal", PvpTurns = kind == MoveKind.Fast ? 1 : null };

    private static async Task<HttpResponseMessage> Upload(HttpClient client, string path, string csv)
    {
        using var body = new StringContent(csv, Encoding.UTF8, "text/csv");
        return await client.PostAsync(new Uri(path, UriKind.Relative), body, Ct);
    }

    private static async Task<ImportReportResponse> WaitForReportAsync(HttpClient client, Uri path)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var report = (await client.GetFromJsonAsync<ImportReportResponse>(path, _json, Ct))!;
            if (report.Status is ImportStatus.Done or ImportStatus.Failed)
            {
                return report;
            }

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException("The collection import did not finish.");
    }
}
