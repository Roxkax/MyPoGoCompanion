using System.Text.Json.Serialization;
using MyPoGoCompanion.Ai;
using MyPoGoCompanion.Api.Account;
using MyPoGoCompanion.Api.Admin;
using MyPoGoCompanion.Api.Auth;
using MyPoGoCompanion.Api.Collection;
using MyPoGoCompanion.Api.Configuration;
using MyPoGoCompanion.Api.Diagnostics;
using MyPoGoCompanion.Api.Filters;
using MyPoGoCompanion.Api.Freshness;
using MyPoGoCompanion.Api.Health;
using MyPoGoCompanion.Api.LiveData;
using MyPoGoCompanion.Api.Moves;
using MyPoGoCompanion.Api.OpenApi;
using MyPoGoCompanion.Api.Pokedex;
using MyPoGoCompanion.Api.Raids;

var builder = WebApplication.CreateBuilder(args);

builder.AddApiTelemetry();

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    // Numbers are numbers: no "42" for 42, so the OpenAPI document says integer, not integer-or-string.
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
builder.Services.AddApiDocument();
builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddWebAppCors(builder.Configuration);
builder.Services.AddApiHealthChecks(builder.Configuration);
builder.Services.AddSignIn(builder.Configuration);
builder.Services.AddSingleton<ImportQueue>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<ImportQueue>());
builder.Services.AddFreshness(builder.Configuration);
builder.Services.AddPokedex();
builder.Services.AddPokemonPage();
builder.Services.AddMoves();
builder.Services.AddMovePage();
builder.Services.AddClientErrors();
builder.Services.AddRunNow(builder.Configuration);
builder.Services.AddBudgetedAi(builder.Configuration);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseUserIdInTelemetry();
app.UseAuthorization();

app.MapApiDocument();
app.MapHealthEndpoints();
app.MapAuthEndpoints();
app.MapAccountEndpoints();
app.MapCollectionImportEndpoints();
app.MapCollectionListEndpoints();
app.MapUserRoleEndpoints();
app.MapRunNowEndpoints();
app.MapAiBudgetEndpoints();
app.MapFreshnessEndpoints();
app.MapLiveDataEndpoints();
app.MapRaidBossPageEndpoints();
app.MapPokedexEndpoints();
app.MapPokemonPageEndpoints();
app.MapMovesEndpoints();
app.MapMovePageEndpoints();
app.MapKeeperFilterEndpoints();
app.MapFilterBuilderEndpoints();
app.MapSavedFilterEndpoints();
app.MapClientErrorEndpoints();

if (app.Environment.IsDevelopment())
{
    await DevelopmentDatabase.MigrateAndSeedAsync(app.Services);
}

await app.RunAsync();
