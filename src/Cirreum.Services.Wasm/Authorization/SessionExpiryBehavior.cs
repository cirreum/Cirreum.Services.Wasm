namespace Cirreum.Authorization;

/// <summary>
/// Specifies what can follow an expired session.
/// </summary>
public enum SessionExpiryBehavior {

	/// <summary>
	/// An expired session stays expired. A new session starts when the user signs in again.
	/// </summary>
	RequireSignIn,

	/// <summary>
	/// <see cref="ISessionManager.ExtendSession"/> starts a new session after an idle expiry, without a new sign-in.
	/// </summary>
	/// <remarks>
	/// The absolute limit stays measured from the sign-in. A session that has reached it stays
	/// expired until the user signs in again.
	/// </remarks>
	AllowContinue

}
