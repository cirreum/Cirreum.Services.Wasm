namespace Cirreum.Authorization;

using System.Globalization;

/// <summary>
/// The stored form of a session: whose it is, when it started, when they signed in, when they
/// were last active, and whether it has expired.
/// </summary>
/// <param name="UserId">The user the session belongs to.</param>
/// <param name="StartedAt">
/// When this session started. A session continued after an idle expiry starts again without a
/// new sign-in, so this is what tells one session from the next.
/// </param>
/// <param name="SignedInAt">When the user signed in, from which the absolute limit is measured.</param>
/// <param name="LastActivityAt">When the user was last active, from which the idle limit is measured.</param>
/// <param name="Expired">Whether the session has expired.</param>
internal sealed record SessionRecord(
	string UserId,
	DateTimeOffset StartedAt,
	DateTimeOffset SignedInAt,
	DateTimeOffset LastActivityAt,
	bool Expired) {

	private const string FormatVersion = "1";
	private const char Separator = '|';
	private const int PartCount = 6;

	/// <summary>
	/// Returns the record as <c>version|startedTicks|signedInTicks|lastActivityTicks|expired|userId</c>.
	/// </summary>
	/// <remarks>
	/// The user id is last because it is the only part that may contain the separator.
	/// </remarks>
	internal string Serialize() => string.Join(
		Separator,
		FormatVersion,
		this.StartedAt.UtcTicks.ToString(CultureInfo.InvariantCulture),
		this.SignedInAt.UtcTicks.ToString(CultureInfo.InvariantCulture),
		this.LastActivityAt.UtcTicks.ToString(CultureInfo.InvariantCulture),
		this.Expired ? "1" : "0",
		this.UserId);

	/// <summary>
	/// Parses <paramref name="text"/>, returning <see langword="null"/> when it is not a record
	/// this version wrote.
	/// </summary>
	internal static SessionRecord? Parse(string? text) {
		if (string.IsNullOrEmpty(text)) {
			return null;
		}

		var parts = text.Split(Separator, PartCount);
		if (parts.Length != PartCount
			|| parts[0] != FormatVersion
			|| !TryParseTicks(parts[1], out var startedAt)
			|| !TryParseTicks(parts[2], out var signedInAt)
			|| !TryParseTicks(parts[3], out var lastActivityAt)
			|| parts[4] is not ("0" or "1")
			|| parts[5].Length == 0) {
			return null;
		}

		return new SessionRecord(parts[5], startedAt, signedInAt, lastActivityAt, parts[4] == "1");
	}

	// A recorded time outside these years was not written by this code. Rejecting it also
	// keeps every time that is read far from the ends of the range, where adding a timeout
	// to it would overflow.
	private static readonly long EarliestTicks = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;
	private static readonly long LatestTicks = new DateTimeOffset(3000, 1, 1, 0, 0, 0, TimeSpan.Zero).UtcTicks;

	private static bool TryParseTicks(string text, out DateTimeOffset value) {
		if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
			&& ticks >= EarliestTicks
			&& ticks <= LatestTicks) {
			value = new DateTimeOffset(ticks, TimeSpan.Zero);
			return true;
		}
		value = default;
		return false;
	}

}
