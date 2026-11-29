namespace Cirreum.Authorization;

/// <summary>
/// Monitors the signed-in user's session for idle and absolute timeout.
/// </summary>
/// <remarks>
/// A session starts when a user signs in. It lasts for the <see cref="SessionOptions.Idle"/>
/// timeout after the last activity and for no longer than the <see cref="SessionOptions.Absolute"/>
/// timeout after sign-in, whichever of the two limits are set.
/// </remarks>
public interface ISessionManager {

	/// <summary>
	/// Gets the unique identifier of this session manager instance.
	/// </summary>
	string SessionId { get; }

	/// <summary>
	/// Gets where the session is in its lifetime.
	/// </summary>
	SessionStatus Status { get; }

	/// <summary>
	/// Gets the limit the session is under.
	/// </summary>
	/// <value>
	/// When <see cref="Status"/> is <see cref="SessionStatus.Warning"/>, the limit being warned
	/// of; when <see cref="SessionStatus.Expired"/>, <see cref="SessionLimit.Absolute"/> once the
	/// absolute limit has been reached and <see cref="SessionLimit.Idle"/> until then; otherwise,
	/// the limit that falls first.
	/// </value>
	/// <remarks>
	/// <see cref="ExtendSession"/> moves the deadline of <see cref="SessionLimit.Idle"/> only.
	/// The value can change without <see cref="Status"/> changing: extending a session warned of
	/// its idle limit can leave it warned of its absolute one.
	/// </remarks>
	SessionLimit Limit { get; }

	/// <summary>
	/// Gets the time until <see cref="Limit"/> is reached.
	/// </summary>
	/// <value>
	/// The time remaining, or <see cref="TimeSpan.Zero"/> when <see cref="Status"/> is
	/// <see cref="SessionStatus.Inactive"/> or <see cref="SessionStatus.Expired"/>.
	/// </value>
	TimeSpan TimeRemaining { get; }

	/// <summary>
	/// Occurs when a session starts or is resumed.
	/// </summary>
	event Action? SessionStarted;

	/// <summary>
	/// Occurs when the session expires.
	/// </summary>
	/// <remarks>
	/// A subscriber added after the session expired is not called. Read <see cref="Status"/> to
	/// learn the current state.
	/// </remarks>
	event Action<SessionLimit>? SessionExpired;

	/// <summary>
	/// Occurs when <see cref="Status"/> changes.
	/// </summary>
	event Action<SessionStatus>? StatusChanged;

	/// <summary>
	/// Records user activity.
	/// </summary>
	/// <remarks>
	/// Extends a live session unless <see cref="IdleLimitOptions.TrackUserActivity"/> is
	/// <see langword="false"/> or <see cref="IdleLimitOptions.RequireExplicitKeepAlive"/> is
	/// <see langword="true"/>, or a prompt declared with <see cref="BeginWarningPrompt"/> is asking
	/// the user to answer an idle warning. A session past its deadline expires and is not extended.
	/// </remarks>
	void RecordActivity();

	/// <summary>
	/// Declares that a prompt is asking the user to answer a warning.
	/// </summary>
	/// <returns>An object that ends the declaration when disposed.</returns>
	/// <remarks>
	/// While a prompt is declared, user interaction and HTTP calls do not extend a session that
	/// is in <see cref="SessionStatus.Warning"/> for <see cref="SessionLimit.Idle"/>; only
	/// <see cref="ExtendSession"/> does. Outside that warning they extend the session as usual.
	/// </remarks>
	IDisposable BeginWarningPrompt();

	/// <summary>
	/// Extends the session at the user's request.
	/// </summary>
	/// <remarks>
	/// Extends a live session. A session past its deadline expires and is not extended. An
	/// expired session starts again only when <see cref="SessionOptions.ExpiryBehavior"/> is
	/// <see cref="SessionExpiryBehavior.AllowContinue"/> and <see cref="Limit"/> is
	/// <see cref="SessionLimit.Idle"/>; the absolute limit stays measured from the sign-in.
	/// </remarks>
	void ExtendSession();

	/// <summary>
	/// Ends the session and removes its stored record.
	/// </summary>
	/// <remarks>
	/// <see cref="Status"/> becomes <see cref="SessionStatus.Inactive"/>, and a new session starts
	/// the next time a signed-in user is published, whether by a sign-in or by a refresh of the
	/// current user. Call this immediately before sending a user to sign in again without
	/// signing out.
	/// </remarks>
	void EndSession();

}
