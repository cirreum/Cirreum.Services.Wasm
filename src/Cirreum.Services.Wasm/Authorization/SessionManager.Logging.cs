namespace Cirreum.Authorization;

using Microsoft.Extensions.Logging;

/// <summary>
/// Source-generated logging extensions for the session manager and its record store.
/// </summary>
internal static partial class SessionManagerLogging {

	[LoggerMessage(
		EventId = 2001,
		Level = LogLevel.Trace,
		Message = "No signed-in user. Session monitoring stopped.")]
	public static partial void LogUserSignedOut(this ILogger logger);

	[LoggerMessage(
		EventId = 2002,
		Level = LogLevel.Trace,
		Message = "Session started for '{UserName}'.")]
	public static partial void LogSessionStarted(this ILogger logger, string userName);

	[LoggerMessage(
		EventId = 2003,
		Level = LogLevel.Trace,
		Message = "Session resumed for '{UserName}' from its stored record.")]
	public static partial void LogSessionResumed(this ILogger logger, string userName);

	[LoggerMessage(
		EventId = 2004,
		Level = LogLevel.Trace,
		Message = "Session continued after expiry for '{UserName}'.")]
	public static partial void LogSessionContinued(this ILogger logger, string userName);

	[LoggerMessage(
		EventId = 2005,
		Level = LogLevel.Trace,
		Message = "Session status is {Status} for '{UserName}'.")]
	public static partial void LogSessionStatusChanged(this ILogger logger, SessionStatus status, string? userName);

	[LoggerMessage(
		EventId = 2008,
		Level = LogLevel.Information,
		Message = "Session expired for '{UserName}'")]
	public static partial void LogSessionExpired(this ILogger logger, string userName);

	[LoggerMessage(
		EventId = 2009,
		Level = LogLevel.Error,
		Message = "Exception thrown by SessionStarted event subscriber")]
	public static partial void LogSessionStartedError(this ILogger logger, Exception ex);

	[LoggerMessage(
		EventId = 2010,
		Level = LogLevel.Error,
		Message = "Exception thrown by SessionExpired event subscriber")]
	public static partial void LogSessionExpiredError(this ILogger logger, Exception ex);

	[LoggerMessage(
		EventId = 2011,
		Level = LogLevel.Error,
		Message = "Exception thrown by StatusChanged event subscriber for status {Status}")]
	public static partial void LogStatusChangedError(this ILogger logger, Exception ex, SessionStatus status);

	[LoggerMessage(
		EventId = 2012,
		Level = LogLevel.Warning,
		Message = "The session record could not be read from or written to browser storage. The session continues on what it holds in memory.")]
	public static partial void LogSessionStoreError(this ILogger logger, Exception ex);

	[LoggerMessage(
		EventId = 2013,
		Level = LogLevel.Error,
		Message = "A session operation failed.")]
	public static partial void LogSessionTaskError(this ILogger logger, Exception ex);

	[LoggerMessage(
		EventId = 2014,
		Level = LogLevel.Warning,
		Message = "The session activity script could not be loaded or called. User input in the page is not extending the session.")]
	public static partial void LogSessionActivitySourceError(this ILogger logger, Exception ex);

}
