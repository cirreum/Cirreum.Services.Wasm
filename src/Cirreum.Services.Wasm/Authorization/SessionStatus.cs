namespace Cirreum.Authorization;

/// <summary>
/// Specifies where a session is in its lifetime.
/// </summary>
public enum SessionStatus {

	/// <summary>
	/// No session is being monitored: no user is signed in, or session monitoring is disabled.
	/// </summary>
	Inactive,

	/// <summary>
	/// The session is live and outside its warning period.
	/// </summary>
	Active,

	/// <summary>
	/// The session is live and inside the warning period of one of its limits.
	/// </summary>
	Warning,

	/// <summary>
	/// The session has passed its idle or absolute timeout.
	/// </summary>
	Expired

}
