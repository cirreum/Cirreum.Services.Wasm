namespace Cirreum.Authorization;

/// <summary>
/// Specifies which timeout ends a session.
/// </summary>
public enum SessionLimit {

	/// <summary>
	/// The idle timeout, measured from the last activity. Activity moves it.
	/// </summary>
	Idle,

	/// <summary>
	/// The absolute timeout, measured from sign-in. Activity does not move it.
	/// </summary>
	Absolute

}
