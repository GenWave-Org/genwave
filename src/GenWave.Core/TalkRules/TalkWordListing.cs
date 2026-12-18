namespace GenWave.Core.TalkRules;

/// <summary>What the owner sees (F221.14): every entry on the list, and the shipped entries the owner removed.</summary>
public sealed record TalkWordListing(TalkList<TalkWordEntry> OnTheList, TalkList<string> RemovedShipped);
