namespace Cirreum.Authorization;

/// <summary>
/// Keeps no record, so every page load starts a new session.
/// </summary>
internal sealed class InMemorySessionRecordStore : ISessionRecordStore {

	public bool IsShared => false;

	public ValueTask<SessionRecord?> ReadAsync() => ValueTask.FromResult<SessionRecord?>(null);

	public ValueTask WriteAsync(SessionRecord record) => ValueTask.CompletedTask;

	public ValueTask ClearAsync() => ValueTask.CompletedTask;

}
