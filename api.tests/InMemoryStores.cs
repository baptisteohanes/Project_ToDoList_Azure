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
        where T : Document =>
        Task.FromResult(documents
            .Where(d => d.Key.Item1 == collection && pks.Contains(d.Key.Pk) && HasType(d.Value.Json, type))
            .Select(d => Parse<T>(d.Value)).ToList());

    public Task<List<CategoryDocument>> FindCategoriesAsync(IReadOnlyCollection<string> ids) =>
        Task.FromResult(documents
            .Where(d => d.Key.Item1 == Collection.Users && ids.Contains(d.Key.Id) && HasType(d.Value.Json, "category"))
            .Select(d => Parse<CategoryDocument>(d.Value)).ToList());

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
