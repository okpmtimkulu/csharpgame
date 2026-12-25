namespace GoLive.Studio.Testing;

/// <summary>A check did not hold. The message is written for the player.</summary>
public sealed class CheckFailedException(string message) : Exception(message);
