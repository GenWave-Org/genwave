namespace GenWave.TalkRules;

/// <summary>
/// One spoken word, with the 's dropped; a decade word ("seventies", "seventy's") is reduced to its tens word and marked
/// <paramref name="Decade"/>.
/// </summary>
internal readonly record struct YearToken(string Word, bool Decade);
