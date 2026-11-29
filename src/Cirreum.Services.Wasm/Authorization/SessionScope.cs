namespace Cirreum.Authorization;

/// <summary>
/// Specifies how far a session reaches within the browser.
/// </summary>
public enum SessionScope {

	/// <summary>
	/// Each tab or window has its own session.
	/// </summary>
	Tab,

	/// <summary>
	/// Every tab and window of the application in the browser shares one session: activity in
	/// one keeps the others alive, and expiry in one expires them all.
	/// </summary>
	Browser

}
