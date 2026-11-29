namespace Cirreum.Authorization;

/// <summary>
/// Derives a session's status from the clock.
/// </summary>
/// <remarks>
/// The status is a function of the current time, the sign-in time, and the last-activity time.
/// Nothing is counted down, so a timer that fires late — or not at all while a tab is
/// suspended — cannot change the answer.
/// </remarks>
internal static class SessionClock {

	/// <summary>
	/// A clock found behind a recorded time by less than this is treated as no time having
	/// passed; by more than this, the session is treated as expired.
	/// </summary>
	internal static readonly TimeSpan SkewTolerance = TimeSpan.FromMinutes(1);

	internal static SessionReading Read(
		DateTimeOffset now,
		DateTimeOffset signedInAt,
		DateTimeOffset lastActivityAt,
		SessionLimits limits) {

		var first = FirstLimit(signedInAt, lastActivityAt, limits);

		// The tolerance is added to the current time rather than taken from a recorded one,
		// which may be any value a stored record held.
		var latestBelievable = now + SkewTolerance;
		if (lastActivityAt > latestBelievable || signedInAt > latestBelievable) {
			return Expired(first);
		}
		if (now < lastActivityAt) {
			now = lastActivityAt;
		}

		// Time left before each limit, and before each limit's warning period begins.
		// A limit that is not configured is never reached.
		var idleLeft = limits.IdleTimeout is { } idle ? lastActivityAt + idle - now : TimeSpan.MaxValue;
		var absoluteLeft = limits.AbsoluteTimeout is { } absolute ? signedInAt + absolute - now : TimeSpan.MaxValue;

		if (idleLeft <= TimeSpan.Zero || absoluteLeft <= TimeSpan.Zero) {
			return Expired(first);
		}

		var idleWarns = idleLeft <= limits.IdleWarning;
		var absoluteWarns = absoluteLeft <= limits.AbsoluteWarning;

		// The reading next changes when a limit is reached, or when one that is not yet
		// warning begins to.
		var nextCheck = Min(
			idleWarns ? idleLeft : Until(idleLeft, limits.IdleWarning),
			absoluteWarns ? absoluteLeft : Until(absoluteLeft, limits.AbsoluteWarning));

		if (idleWarns || absoluteWarns) {
			// Each limit warns inside its own period. When both do, the nearer one is reported,
			// and the absolute one when they fall together, since activity cannot move it.
			var limit = absoluteWarns && (!idleWarns || absoluteLeft <= idleLeft)
				? SessionLimit.Absolute
				: SessionLimit.Idle;
			var left = limit == SessionLimit.Absolute ? absoluteLeft : idleLeft;
			return new SessionReading(SessionStatus.Warning, limit, left, nextCheck);
		}

		return new SessionReading(SessionStatus.Active, first, Min(idleLeft, absoluteLeft), nextCheck);
	}

	/// <summary>
	/// Determines which limit falls first. When both fall at the same moment the absolute one
	/// is reported, since activity cannot move it.
	/// </summary>
	internal static SessionLimit FirstLimit(
		DateTimeOffset signedInAt,
		DateTimeOffset lastActivityAt,
		SessionLimits limits) {

		if (limits.AbsoluteTimeout is not { } absolute) {
			return SessionLimit.Idle;
		}
		if (limits.IdleTimeout is not { } idle) {
			return SessionLimit.Absolute;
		}
		return signedInAt + absolute <= lastActivityAt + idle
			? SessionLimit.Absolute
			: SessionLimit.Idle;
	}

	/// <summary>
	/// Determines which limit an expired session is held by: the absolute one once it has been
	/// reached, since nothing short of a sign-in answers it, and otherwise the idle one.
	/// </summary>
	internal static SessionLimit ReachedLimit(
		DateTimeOffset now,
		DateTimeOffset signedInAt,
		SessionLimits limits) {

		if (limits.AbsoluteTimeout is not { } absolute) {
			return SessionLimit.Idle;
		}
		return limits.IdleTimeout is null || now >= signedInAt + absolute
			? SessionLimit.Absolute
			: SessionLimit.Idle;
	}

	private static TimeSpan Until(TimeSpan left, TimeSpan warning) =>
		left == TimeSpan.MaxValue ? TimeSpan.MaxValue : left - warning;

	private static TimeSpan Min(TimeSpan a, TimeSpan b) => a <= b ? a : b;

	private static SessionReading Expired(SessionLimit limit) =>
		new(SessionStatus.Expired, limit, TimeSpan.Zero, TimeSpan.Zero);

}
