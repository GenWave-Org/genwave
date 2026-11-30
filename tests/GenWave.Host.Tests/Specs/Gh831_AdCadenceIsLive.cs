// gh-#831 — The ad cadence setting is seen live
//
// BDD specification — xUnit through the deployed entry point (WebApplicationFactory<Program> against a real
// ephemeral Postgres, the Story409 arc idiom). A PUT /api/settings write goes through the REAL
// StationSettingsStore → station.settings → overlay Reload() → IOptionsMonitor<StationOptions>, and the facts
// read the very providers the break planner reads, with no api restart in between.

using System.Net;
using System.Net.Http.Json;
using GenWave.Core.Abstractions;
using GenWave.Host.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GenWave.Host.Tests.Specs;

public static class FeatureTheAdCadenceSettingIsSeenLive
{
    [Collection(Gh831Collection.Name), Trait("Category", "Integration")]
    public sealed class ScenarioAPutReachesTheProvidersWithoutARestart(Gh831Arc arc)
    {
        [Fact]
        public void ThePutIsAccepted() => Assert.Equal(HttpStatusCode.OK, arc.PutStatus);

        [Fact]
        public void TheAdCadenceStartsAtTheDefault() => Assert.Equal(0, arc.AdEveryBefore);

        [Fact]
        public void TheAdProviderReadsTheNewValue() => Assert.Equal(1, arc.AdEveryAfter);

        [Fact]
        public void TheStationIdProviderReadsTheNewValue() => Assert.Equal(7, arc.StationIdEveryAfter);
    }
}

[CollectionDefinition(Name)]
public sealed class Gh831Collection : ICollectionFixture<Gh831Arc>
{
    public const string Name = "Gh831AdCadenceIsLive";
}

/// <summary>One write through the real HTTP pipeline and store; the providers are read before and after it.</summary>
public sealed class Gh831Arc : IAsyncLifetime
{
    public HttpStatusCode PutStatus { get; private set; }
    public int AdEveryBefore { get; private set; } = -1;
    public int AdEveryAfter { get; private set; } = -1;
    public int StationIdEveryAfter { get; private set; } = -1;

    public async Task InitializeAsync()
    {
        await using var database = await Gh831Database.StartAsync();
        await using var factory = new Gh831WebFactory(database);
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { password = Gh831WebFactory.Password });
        if (login.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {login.StatusCode}");

        var ads = factory.Services.GetRequiredService<IAdCadenceProvider>();
        var cadence = factory.Services.GetRequiredService<ICadenceProvider>();
        AdEveryBefore = ads.Current;

        using var put = await client.PutAsJsonAsync("/api/settings", new[]
        {
            new { key = "Station:Ads:EveryNUnits", value = "1" },
            new { key = "Station:Cadence:StationIdEveryNUnits", value = "7" },
        });
        PutStatus = put.StatusCode;

        AdEveryAfter = ads.Current;
        StationIdEveryAfter = cadence.Current.StationIdEveryNUnits;
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

file sealed class Gh831WebFactory(Gh831Database db) : WebApplicationFactory<Program>
{
    public const string Password = "test-password-gh831-ad-cadence";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", db.LibraryConnectionString);
        builder.UseSetting("ConnectionStrings:Station", db.StationConnectionString);
        builder.UseSetting("Admin:Password", Password);
        builder.UseSetting("Station:Id", "genwave-1");
        builder.UseSetting("Station:Name", "GWAV 108.8");
        builder.UseSetting("Station:Voice", "af_heart");
        builder.UseSetting("Station:Scope:LibraryIds:0", "1");
        builder.UseSetting("Station:Ads:EveryNUnits", "0");

        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }
}

file sealed class Gh831Database : EphemeralStationDatabase
{
    Gh831Database(string project, string composeFile, string libraryConnectionString, string stationConnectionString)
        : base(project, composeFile, libraryConnectionString, stationConnectionString)
    {
    }

    public static async Task<Gh831Database> StartAsync()
    {
        var (project, composeFile, library, station) = Provision("genwave-gh831");
        var db = new Gh831Database(project, composeFile, library, station);
        await db.WaitForSchemaAsync();
        return db;
    }
}
