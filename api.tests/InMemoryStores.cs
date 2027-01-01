using System.Text.Json;
using TodoApi.Data;
using TodoApi.Services;

namespace TodoApi.Tests;

/// <summary>Mimics the partitioning, ETag and serialization behavior of the Cosmos DB store.</summary>
internal sealed class InMemoryStore : IDocumentStore
{
    private readonly Dictionary<(Collection, string Pk, string Id), (string Json, string ETag)> documents = [];
    private int version;

    /// <summary>Runs once, just before the next replace or conditional delete, to simulate a concurrent writer.</summary>
    public Func<Task>? BeforeNextConditionalWrite { get; set; }
    public Func<Task>? BeforePartitionLookup { get; set; }

    public List<string> TaskQueryPartitions { get; } = [];
    public int FullTaskQueries { get; private set; }

    public Task<T?> ReadAsync<T>(Collection collection, string pk, string id) where T : Document =>
        Task.FromResult(documents.TryGetValue((collection, pk, id), out var found) ? Parse<T>(found) : null);

    public Task<T> CreateAsync<T>(Collection collection, T document) where T : Document =>
        documents.ContainsKey((collection, document.Pk, document.Id))
            ? throw new ConcurrencyException()
            : UpsertAsync(collection, document);

    public async Task<T> ReplaceAsync<T>(Collection collection, T document) where T : Document
    {
        await InterfereAsync();
        return documents.TryGetValue((collection, document.Pk, document.Id), out var found) && found.ETag == document.ETag
            ? await UpsertAsync(collection, document)
            : throw new ConcurrencyException();
    }

    public Task<T> UpsertAsync<T>(Collection collection, T document) where T : Document
    {
        var stored = (JsonSerializer.Serialize(document, Json.Options), $"v{++version}");
        documents[(collection, document.Pk, document.Id)] = stored;
        return Task.FromResult(Parse<T>(stored));
    }

    public async Task DeleteAsync(Collection collection, string pk, string id, string? etag = null)
    {
        if (etag is not null)
        {
            await InterfereAsync();
            if (!documents.TryGetValue((collection, pk, id), out var found) || found.ETag != etag)
            {
                throw new ConcurrencyException();
            }
        }

        documents.Remove((collection, pk, id));
    }

    public Task<List<T>> QueryAsync<T>(Collection collection, string type, IReadOnlyCollection<string> pks)
        where T : Document
    {
        if (type == "task") FullTaskQueries++;
        return Task.FromResult(documents
            .Where(d => d.Key.Item1 == collection && pks.Contains(d.Key.Pk) && HasType(d.Value.Json, type))
            .Select(d => Parse<T>(d.Value)).ToList());
    }

    public Task<List<CategoryDocument>> FindCategoriesAsync(IReadOnlyCollection<string> ids) =>
        Task.FromResult(documents
            .Where(d => d.Key.Item1 == Collection.Users && ids.Contains(d.Key.Id) && HasType(d.Value.Json, "category"))
            .Select(d => Parse<CategoryDocument>(d.Value)).ToList());

    public async Task<List<TaskDocument>> PendingMovesAsync(string listId)
    {
        if (BeforePartitionLookup is not null) await BeforePartitionLookup();
        return FilteredTasks(listId, null, null).Where(t => t.Move is not null).ToList();
    }

    public async Task<int> CountTasksAsync(string listId, bool? completed, string? search, IReadOnlyCollection<string> excludedIds)
    {
        if (BeforePartitionLookup is not null) await BeforePartitionLookup();
        lock (TaskQueryPartitions) TaskQueryPartitions.Add(listId);
        return FilteredTasks(listId, completed, search).Count(t => !excludedIds.Contains(t.Id));
    }

    public Task<List<TaskDocument>> QueryTasksAsync(
        string listId, bool completed, string? search, int skip, int limit, IReadOnlyCollection<string> excludedIds) =>
        Task.FromResult(FilteredTasks(listId, completed, search).Where(t => !excludedIds.Contains(t.Id))
            .OrderByDescending(t => t.Order).ThenBy(t => t.Id, StringComparer.Ordinal).Skip(skip).Take(limit).ToList());

    public Task<List<string>> TaskCategoryIdsAsync(IReadOnlyCollection<string> listIds) =>
        Task.FromResult(documents
            .Where(d => d.Key.Item1 == Collection.Lists && listIds.Contains(d.Key.Pk) && HasType(d.Value.Json, "task"))
            .SelectMany(d => JsonDocument.Parse(d.Value.Json).RootElement.GetProperty("categoryIds")
                .EnumerateArray().Select(id => id.GetString()!))
            .Distinct().ToList());

    public Task<double?> MaxTaskOrderAsync(string listId) =>
        Task.FromResult(FilteredTasks(listId, null, null).Select(t => (double?)t.Order).Max());

    private IEnumerable<TaskDocument> FilteredTasks(string listId, bool? completed, string? search) =>
        documents.Where(d => d.Key.Item1 == Collection.Lists && d.Key.Pk == listId && HasType(d.Value.Json, "task"))
            .Select(d => Parse<TaskDocument>(d.Value))
            .Where(t => completed is null || t.Completed == completed)
            .Where(t => search is null || t.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
                || t.Note?.Contains(search, StringComparison.OrdinalIgnoreCase) == true);

    private async Task InterfereAsync()
    {
        var action = BeforeNextConditionalWrite;
        BeforeNextConditionalWrite = null;
        if (action is not null)
        {
            await action();
        }
    }

    private static bool HasType(string json, string type) =>
        JsonDocument.Parse(json).RootElement.GetProperty("type").GetString() == type;

    private static T Parse<T>((string Json, string ETag) stored) where T : Document
    {
        var document = JsonSerializer.Deserialize<T>(stored.Json, Json.Options)!;
        document.ETag = stored.ETag;
        return document;
    }
}

internal sealed class InMemoryFiles : IFileStore
{
    public Dictionary<string, byte[]> Files { get; } = [];

    public Task SaveAsync(string path, Stream content, string contentType)
    {
        using var copy = new MemoryStream();
        content.CopyTo(copy);
        Files[path] = copy.ToArray();
        return Task.CompletedTask;
    }

    public Task<Stream?> OpenAsync(string path) =>
        Task.FromResult<Stream?>(Files.TryGetValue(path, out var bytes) ? new MemoryStream(bytes) : null);

    public Task DeleteAsync(string path)
    {
        Files.Remove(path);
        return Task.CompletedTask;
    }
}
