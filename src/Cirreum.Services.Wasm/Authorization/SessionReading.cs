namespace Cirreum.Authorization;

/// <summary>
/// Where a session stands at one instant.
/// </summary>
/// <param name="Status">The status at that instant: Active, Warning, or Expired.</param>
/// <param name="Limit">
/// The limit the reading is about: in Warning, the one being warned of; when Expired, the one
/// that was reached; otherwise the one that falls first.
/// </param>
/// <param name="Remaining">The time until <paramref name="Limit"/> is reached; zero when expired.</param>
/// <param name="NextCheck">The time until the reading next changes; zero when expired.</param>
internal readonly record struct SessionReading(
	SessionStatus Status,
	SessionLimit Limit,
	TimeSpan Remaining,
	TimeSpan NextCheck);
