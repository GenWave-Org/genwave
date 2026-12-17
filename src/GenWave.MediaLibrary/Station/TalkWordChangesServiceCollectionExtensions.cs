using GenWave.Core.TalkRules;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace GenWave.MediaLibrary.Station;

/// <summary>DI wiring for the overused-words change store (SPEC F221.10, STORY-581).</summary>
public static class TalkWordChangesServiceCollectionExtensions
{
    /// <summary>Registers the Postgres <see cref="ITalkWordChanges"/> over a lazy station_svc data source.</summary>
    public static IServiceCollection AddTalkWordChangesStore(this IServiceCollection services, string connectionString) =>
        services.Replace(ServiceDescriptor.Singleton<ITalkWordChanges>(_ =>
            new TalkWordChangesRepository(
                new Lazy<NpgsqlDataSource>(() => new NpgsqlDataSourceBuilder(connectionString).Build()))));
}
