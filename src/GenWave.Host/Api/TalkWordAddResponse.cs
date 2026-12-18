namespace GenWave.Host.Api;

/// <summary>How an add ended: <c>Result</c> is <see cref="Added"/> (added, or a removed shipped entry put back) or <see cref="AlreadyThere"/>.</summary>
public sealed record TalkWordAddResponse(string Entry, string Result)
{
    public const string Added = "added";

    public const string AlreadyThere = "already-there";
}
