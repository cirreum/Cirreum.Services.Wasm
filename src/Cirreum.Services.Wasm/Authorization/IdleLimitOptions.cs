namespace Cirreum.Authorization;

/// <summary>
/// Configuration for the idle limit of a session, measured from the last activity.
/// </summary>
public sealed class IdleLimitOptions {

	/// <summary>
	/// Gets or sets how long a session lasts after the last activity.
	/// </summary>
	/// <value>A positive duration. The default is 30 minutes.</value>
	public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(30);

	/// <summary>
	/// Gets or sets how long before the idle limit the session enters <see cref="SessionStatus.Warning"/>.
	/// </summary>
	/// <value>
	/// A duration of at least <see cref="SessionOptions.MinimumWarning"/> and shorter than
	/// <see cref="Timeout"/>. The default is 3 minutes.
	/// </value>
	public TimeSpan Warning { get; set; } = TimeSpan.FromMinutes(3);

	/// <summary>
	/// Gets or sets a value indicating whether user interaction counts as activity.
	/// </summary>
	/// <value>
	/// <see langword="true"/> if keyboard, pointer, and scroll input, and
	/// <see cref="ISessionManager.RecordActivity"/>, extend the session; otherwise,
	/// <see langword="false"/>. The default is <see langword="true"/>.
	/// </value>
	public bool TrackUserActivity { get; set; } = true;

	/// <summary>
	/// Gets or sets a value indicating whether HTTP calls count as activity.
	/// </summary>
	/// <value>
	/// <see langword="true"/> if requests sent through <see cref="SessionHttpHandler"/> extend the
	/// session; otherwise, <see langword="false"/>. The default is <see langword="true"/>.
	/// </value>
	public bool TrackApiCalls { get; set; } = true;

	/// <summary>
	/// Gets or sets a value indicating whether only <see cref="ISessionManager.ExtendSession"/> extends the session.
	/// </summary>
	/// <value>
	/// <see langword="true"/> to ignore user interaction and HTTP calls, whatever
	/// <see cref="TrackUserActivity"/> and <see cref="TrackApiCalls"/> are set to; otherwise,
	/// <see langword="false"/>. The default is <see langword="false"/>.
	/// </value>
	public bool RequireExplicitKeepAlive { get; set; }

}
