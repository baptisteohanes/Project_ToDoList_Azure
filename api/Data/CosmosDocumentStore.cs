using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.Azure.Cosmos;

namespace TodoApi.Data;

public sealed class CosmosDocumentStore(Database database) : IDocumentStore
{
    // Keeps each IN clause, and so each query, to a reasonable size.
    private const int QueryChunkSize = 100;

    private readonly Container users = database.GetContainer("users");
    private readonly Container lists = database.GetContainer("lists");

    public async Task<T?> ReadAsync<T>(Collection collection, string pk, string id) where T : Document
    {
        try
        {
            return await For(collection).ReadItemAsync<T>(id, new PartitionKey(pk));
        }
        catch (CosmosException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<T> CreateAsync<T>(Collection collection, T document) where T : Document
    {
        try
        {
            return await For(collection).CreateItemAsync(document, new PartitionKey(document.Pk));
        }
        catch (CosmosException e) when (e.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ConcurrencyException();
        }
    }

    public async Task<T> ReplaceAsync<T>(Collection collection, T document) where T : Document
    {
        try
        {
            return await For(collection).ReplaceItemAsync(
                document, document.Id, new PartitionKey(document.Pk), new() { IfMatchEtag = document.ETag });
        }
        catch (CosmosException e) when (e.StatusCode is HttpStatusCode.PreconditionFailed or HttpStatusCode.NotFound)
        {
            throw new ConcurrencyException();
        }
    }

    public async Task<T> UpsertAsync<T>(Collection collection, T document) where T : Document =>
        await For(collection).UpsertItemAsync(document, new PartitionKey(document.Pk));

    public async Task DeleteAsync(Collection collection, string pk, string id, string? etag = null)
    {
        using var response = await For(collection).DeleteItemStreamAsync(
            id, new PartitionKey(pk), new() { IfMatchEtag = etag });
        if (response.StatusCode == HttpStatusCode.PreconditionFailed
            || (response.StatusCode == HttpStatusCode.NotFound && etag is not null))
        {
            throw new ConcurrencyException();
        }

        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            response.EnsureSuccessStatusCode();
        }
    }

    public Task<List<T>> QueryAsync<T>(Collection collection, string type, IReadOnlyCollection<string> pks)
        where T : Document => QueryInAsync<T>(For(collection), type, "pk", pks);

    public Task<List<CategoryDocument>> FindCategoriesAsync(IReadOnlyCollection<string> ids) =>
        QueryInAsync<CategoryDocument>(users, "category", "id", ids);

    private static async Task<List<T>> QueryInAsync<T>(
        Container container, string type, string field, IReadOnlyCollection<string> values)
    {
        var results = new List<T>();
        foreach (var chunk in values.Chunk(QueryChunkSize))
        {
            var parameters = string.Join(',', chunk.Select((_, i) => $"@v{i}"));
            var query = new QueryDefinition($"SELECT * FROM c WHERE c.type = @type AND c.{field} IN ({parameters})")
                .WithParameter("@type", type);
            for (var i = 0; i < chunk.Length; i++)
            {
                query.WithParameter($"@v{i}", chunk[i]);
            }

            using var iterator = container.GetItemQueryIterator<T>(query);
            while (iterator.HasMoreResults)
            {
                results.AddRange(await iterator.ReadNextAsync());
            }
        }

        return results;
    }

    private Container For(Collection collection) => collection switch
    {
        Collection.Users => users,
        Collection.Lists => lists,
        _ => throw new SwitchExpressionException(collection),
    };
}
