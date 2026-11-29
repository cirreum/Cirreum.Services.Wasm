namespace Cirreum.Authorization;

/// <summary>
/// Configuration for the absolute limit of a session, measured from sign-in.
/// </summary>
public sealed class AbsoluteLimitOptions {

	/// <summary>
	/// Gets or sets how long a session lasts after sign-in, regardless of activity.
	/// </summary>
	/// <value>A positive duration.</value>
	public required TimeSpan Timeout { get; set; }

	/// <summary>
	/// Gets or sets how long before the absolute limit the session enters <see cref="SessionStatus.Warning"/>.
	/// </summary>
	/// <value>
	/// A duration of at least <see cref="SessionOptions.MinimumWarning"/> and shorter than
	/// <see cref="Timeout"/>. The default is 5 minutes.
	/// </value>
	public TimeSpan Warning { get; set; } = TimeSpan.FromMinutes(5);

}
