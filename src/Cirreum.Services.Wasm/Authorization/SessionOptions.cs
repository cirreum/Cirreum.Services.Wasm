namespace Cirreum.Authorization;

/// <summary>
/// Configuration options for session management and idle timeout monitoring.
/// </summary>
public class SessionOptions {

	/// <summary>
	/// The default value of <see cref="LogoutUrl"/>.
	/// </summary>
	public const string DefaultLogoutUrl = "authentication/logout";

	/// <summary>
	/// Gets or sets a value indicating whether session monitoring is enabled.
	/// </summary>
	/// <value>
	/// <see langword="true"/> to enable session monitoring; otherwise, <see langword="false"/>.
	/// The default is <see langword="false"/>.
	/// </value>
	public bool Enabled { get; set; }

	/// <summary>
	/// The shortest warning period a limit accepts.
	/// </summary>
	public static readonly TimeSpan MinimumWarning = TimeSpan.FromSeconds(20);

	/// <summary>
	/// The longest timeout a limit accepts.
	/// </summary>
	public static readonly TimeSpan MaximumTimeout = TimeSpan.FromDays(365);

	/// <summary>
	/// Gets or sets the idle limit.
	/// </summary>
	/// <value>
	/// The idle limit, or <see langword="null"/> for a session that activity does not affect.
	/// The default is a 30-minute timeout with a 3-minute warning.
	/// </value>
	public IdleLimitOptions? Idle { get; set; } = new();

	/// <summary>
	/// Gets or sets the absolute limit.
	/// </summary>
	/// <value>
	/// The absolute limit, or <see langword="null"/> for none. The default is <see langword="null"/>.
	/// </value>
	/// <remarks>
	/// At least one of <see cref="Idle"/> and <see cref="Absolute"/> is required.
	/// </remarks>
	public AbsoluteLimitOptions? Absolute { get; set; }

	/// <summary>
	/// Gets or sets a value indicating whether a session continues across a page reload.
	/// </summary>
	/// <value>
	/// <see langword="true"/> to store the session in the browser so that a reload, or a tab the
	/// browser discarded and restored, resumes it or finds it expired; <see langword="false"/>
	/// to start a new session on every load. The default is <see langword="true"/>.
	/// </value>
	public bool ResumeAfterReload { get; set; } = true;

	/// <summary>
	/// Gets or sets what can follow an expired session.
	/// </summary>
	/// <value>The default is <see cref="SessionExpiryBehavior.RequireSignIn"/>.</value>
	public SessionExpiryBehavior ExpiryBehavior { get; set; } = SessionExpiryBehavior.RequireSignIn;

	/// <summary>
	/// Gets or sets how far a session reaches within the browser.
	/// </summary>
	/// <value>
	/// The default is <see cref="SessionScope.Tab"/>. <see cref="SessionScope.Browser"/> requires
	/// <see cref="ResumeAfterReload"/>.
	/// </value>
	public SessionScope Scope { get; set; } = SessionScope.Tab;

	/// <summary>
	/// Gets or sets the URL the user is sent to when signing out of an expired session.
	/// </summary>
	/// <value>A relative or absolute URL. The default is <see cref="DefaultLogoutUrl"/>.</value>
	public string LogoutUrl { get; set; } = DefaultLogoutUrl;

}
