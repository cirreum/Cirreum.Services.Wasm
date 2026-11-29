namespace Cirreum.Authorization;

using Cirreum.Storage;
using Microsoft.Extensions.Logging;

/// <summary>
/// Keeps the session record in browser storage: session storage for a session scoped to the
/// tab, local storage for one shared across the browser.
/// </summary>
/// <remarks>
/// Storage can be unavailable or full. A failed read is reported as no record and a failed
/// write is dropped, which leaves the session running on what it holds in memory.
/// </remarks>
internal sealed class BrowserSessionRecordStore(
	IAsyncStorageService storage,
	bool isShared,
	ILogger<BrowserSessionRecordStore> logger
) : ISessionRecordStore {

	internal const string StorageKey = "cirreum.session";

	public bool IsShared => isShared;

	public async ValueTask<SessionRecord?> ReadAsync() {
		try {
			return SessionRecord.Parse(await storage.GetItemAsStringAsync(StorageKey));
		} catch (Exception ex) {
			logger.LogSessionStoreError(ex);
			return null;
		}
	}

	public async ValueTask WriteAsync(SessionRecord record) {
		try {
			await storage.SetItemAsStringAsync(StorageKey, record.Serialize());
		} catch (Exception ex) {
			logger.LogSessionStoreError(ex);
		}
	}

	public async ValueTask ClearAsync() {
		try {
			await storage.RemoveItemAsync(StorageKey);
		} catch (Exception ex) {
			logger.LogSessionStoreError(ex);
		}
	}

}
