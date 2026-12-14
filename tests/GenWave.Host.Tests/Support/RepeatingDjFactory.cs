// The booted host with a stub completions endpoint, a fake utterance store and a fake booth-log appender (the Postgres edges), and only
// the booth-log drain loop running. Shared by the crosstalk wire spec. T809 removed the repeating-DJ scenario that rode on it: it
// pinned the old two-call repeat ladder; the rules path is pinned by Story570_RulesModeWire and Story570_RulesModeRepeatCatches_View.

using GenWave.Core.Abstractions;
using GenWave.Host.Tests.Fakes;
using GenWave.Host.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace GenWave.Host.Tests.Specs;

sealed class RepeatingDjFactory(string llmEndpoint, IUtteranceStore store, IBoothLogAppender appender)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Library", "Host=nowhere;Database=test");
        builder.UseSetting("Admin:Password", LlmCompletionsWebFactory.Password);
        builder.UseSetting("Llm:Endpoint", llmEndpoint);
        builder.UseSetting("Llm:Model", LlmCompletionsWebFactory.Model);
        builder.ConfigureTestServices(services =>
        {
            // Keep only the booth-log drain loop; no engine, feeder or other background reach.
            var drain = services.First(d => d.ServiceType == typeof(IHostedService)
                && d.ImplementationType?.Name == "BoothLogDrainService");
            services.RemoveAll<IHostedService>();
            services.Add(drain);
            services.RemoveAll<IUtteranceStore>();
            services.AddSingleton(store);
            services.RemoveAll<IBoothLogAppender>();
            services.AddSingleton(appender);
        });
    }
}
