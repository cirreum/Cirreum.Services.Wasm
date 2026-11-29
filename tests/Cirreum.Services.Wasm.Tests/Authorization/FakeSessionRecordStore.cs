namespace Cirreum.Services.Wasm.Tests.Authorization;

using Cirreum.Authorization;

/// <summary>
/// Keeps the record in a <see cref="SessionStorageArea"/> in its serialized form, completing
/// synchronously.
/// </summary>
internal sealed class FakeSessionRecordStore(SessionStorageArea area, bool isShared) : ISessionRecordStore {

	public bool IsShared => isShared;

	public ValueTask<SessionRecord?> ReadAsync() => ValueTask.FromResult(SessionRecord.Parse(area.Value));

	public ValueTask WriteAsync(SessionRecord record) {
		area.Value = record.Serialize();
		area.Writes++;
		return ValueTask.CompletedTask;
	}

	public ValueTask ClearAsync() {
		area.Value = null;
		return ValueTask.CompletedTask;
	}

}
