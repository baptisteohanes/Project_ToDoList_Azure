namespace TodoApi.Data;

public enum Collection
{
    /// <summary>Private documents, partitioned by user id.</summary>
    Users,

    /// <summary>Lists and their tasks, partitioned by list id.</summary>
    Lists,
}

/// <summary>The document changed or disappeared since it was read, or already exists on create.</summary>
public sealed class ConcurrencyException : Exception;

public interface IDocumentStore
{
    Task<T?> ReadAsync<T>(Collection collection, string pk, string id) where T : Document;

    /// <exception cref="ConcurrencyException">A document with this id already exists.</exception>
    Task<T> CreateAsync<T>(Collection collection, T document) where T : Document;

    /// <exception cref="ConcurrencyException">The stored document no longer matches the ETag.</exception>
    Task<T> ReplaceAsync<T>(Collection collection, T document) where T : Document;

    Task<T> UpsertAsync<T>(Collection collection, T document) where T : Document;

    /// <summary>Without an ETag, succeeds when the document is already gone.</summary>
    /// <exception cref="ConcurrencyException">The stored document is gone or no longer matches the ETag.</exception>
    Task DeleteAsync(Collection collection, string pk, string id, string? etag = null);

    Task<List<T>> QueryAsync<T>(Collection collection, string type, IReadOnlyCollection<string> pks) where T : Document;

    Task<List<TaskDocument>> PendingMovesAsync(string listId);

    Task<int> CountTasksAsync(string listId, bool? completed, string? search, IReadOnlyCollection<string> excludedIds);

    Task<List<TaskDocument>> QueryTasksAsync(string listId, bool completed, string? search, int skip, int limit, IReadOnlyCollection<string> excludedIds);

    Task<List<string>> TaskCategoryIdsAsync(IReadOnlyCollection<string> listIds);

    Task<double?> MaxTaskOrderAsync(string listId);

    Task<List<CategoryDocument>> FindCategoriesAsync(IReadOnlyCollection<string> ids);
}

public static class DocumentStoreExtensions
{
    private const int MaxAttempts = 8;

    /// <summary>Read-modify-write with optimistic concurrency. Returns null when the document does not exist.</summary>
    public static async Task<T?> MutateAsync<T>(
        this IDocumentStore store, Collection collection, string pk, string id, Action<T> change) where T : Document
    {
        for (var attempt = 1; ; attempt++)
        {
            var document = await store.ReadAsync<T>(collection, pk, id);
            if (document is null)
            {
                return null;
            }

            change(document);
            try
            {
                return await store.ReplaceAsync(collection, document);
            }
            catch (ConcurrencyException) when (attempt < MaxAttempts)
            {
                await Task.Delay(Random.Shared.Next(10, 40 * attempt));
            }
        }
    }
}
