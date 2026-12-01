using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace GenWave.Host.Tests.Support;

/// <summary>
/// The one admin sign-in every Host spec uses (gh-#636): <c>POST /api/auth/login</c> with the
/// factory's password, which must answer 204 and leaves the session cookie on the client.
/// Throws rather than asserts so a fixture's <c>InitializeAsync</c> can call it as well as a fact.
/// </summary>
internal static class AdminLogin
{
    public static async Task LoginAsync(HttpClient client, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { password });
        if (response.StatusCode != HttpStatusCode.NoContent)
            throw new InvalidOperationException($"login unexpectedly returned {response.StatusCode}");
    }

    /// <summary>Creates a client off <paramref name="factory"/> and signs it in.</summary>
    public static async Task<HttpClient> LoginAsync<TEntry>(WebApplicationFactory<TEntry> factory, string password)
        where TEntry : class
    {
        var client = factory.CreateClient();
        await LoginAsync(client, password);
        return client;
    }
}
