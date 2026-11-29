namespace Cirreum.Authorization;

/// <summary>
/// Where a session's record is kept between page loads.
/// </summary>
internal interface ISessionRecordStore {

	/// <summary>
	/// Gets a value indicating whether other tabs and windows read and write the same record.
	/// </summary>
	bool IsShared { get; }

	/// <summary>
	/// Reads the stored record, or <see langword="null"/> when there is none or it cannot be read.
	/// </summary>
	ValueTask<SessionRecord?> ReadAsync();

	/// <summary>
	/// Stores <paramref name="record"/>, replacing any stored record.
	/// </summary>
	ValueTask WriteAsync(SessionRecord record);

	/// <summary>
	/// Removes the stored record.
	/// </summary>
	ValueTask ClearAsync();

}
