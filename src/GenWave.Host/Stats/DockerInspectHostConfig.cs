namespace GenWave.Host.Stats;

using System.Text.Json.Serialization;

/// <summary>The <c>HostConfig</c> slice of a docker inspect payload: just the cpu cap (gh-#317).
/// <c>NanoCpus</c> is compose's <c>cpus:</c> in billionths of a core; 0 or absent = uncapped.</summary>
public sealed record DockerInspectHostConfig
{
    [JsonPropertyName("NanoCpus")]
    public long? NanoCpus { get; init; }
}
