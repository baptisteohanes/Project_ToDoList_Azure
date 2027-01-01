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

    public async Task<List<TaskDocument>> PendingMovesAsync(string listId)
    {
        var query = new QueryDefinition("SELECT * FROM c WHERE c.type = 'task' AND IS_DEFINED(c.move.targetId)");
        using var iterator = lists.GetItemQueryIterator<TaskDocument>(query, requestOptions: new() { PartitionKey = new(listId) });
        var result = new List<TaskDocument>();
        while (iterator.HasMoreResults) result.AddRange(await iterator.ReadNextAsync());
        return result;
    }

    public async Task<int> CountTasksAsync(string listId, bool? completed, string? search, IReadOnlyCollection<string> excludedIds)
    {
        var query = TaskQuery("SELECT VALUE COUNT(1)", completed, search, excludedIds);
        using var iterator = lists.GetItemQueryIterator<int>(query, requestOptions: new() { PartitionKey = new(listId) });
        var count = 0;
        while (iterator.HasMoreResults)
        {
            count += (await iterator.ReadNextAsync()).Sum();
        }

        return count;
    }

    public async Task<List<TaskDocument>> QueryTasksAsync(
        string listId, bool completed, string? search, int skip, int limit, IReadOnlyCollection<string> excludedIds)
    {
        var query = TaskQuery("SELECT *", completed, search, excludedIds, " ORDER BY c[\"order\"] DESC, c.id ASC OFFSET @skip LIMIT @limit")
            .WithParameter("@skip", skip).WithParameter("@limit", limit);
        using var iterator = lists.GetItemQueryIterator<TaskDocument>(query, requestOptions: new() { PartitionKey = new(listId) });
        var result = new List<TaskDocument>();
        while (iterator.HasMoreResults)
        {
            result.AddRange(await iterator.ReadNextAsync());
        }

        return result;
    }

    public async Task<List<string>> TaskCategoryIdsAsync(IReadOnlyCollection<string> listIds)
    {
        var results = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync(listIds, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (listId, _) =>
        {
            var query = new QueryDefinition("SELECT DISTINCT VALUE categoryId FROM c JOIN categoryId IN c.categoryIds WHERE c.type = 'task'");
            using var iterator = lists.GetItemQueryIterator<string>(query, requestOptions: new() { PartitionKey = new(listId) });
            while (iterator.HasMoreResults)
                foreach (var id in await iterator.ReadNextAsync()) results.Add(id);
        });
        return [.. results.Distinct()];
    }

    public async Task<double?> MaxTaskOrderAsync(string listId)
    {
        var query = new QueryDefinition("SELECT VALUE MAX(c[\"order\"]) FROM c WHERE c.type = 'task'");
        using var iterator = lists.GetItemQueryIterator<double?>(query, requestOptions: new() { PartitionKey = new(listId) });
        while (iterator.HasMoreResults)
        {
            var result = await iterator.ReadNextAsync();
            if (result.Count > 0) return result.First();
        }

        return null;
    }

    private static QueryDefinition TaskQuery(
        string select, bool? completed, string? search, IReadOnlyCollection<string> excludedIds, string suffix = "")
    {
        var sql = $"{select} FROM c WHERE c.type = 'task'";
        if (completed is not null) sql += " AND c.completed = @completed";
        if (search is not null) sql += " AND (CONTAINS(c.title, @search, true) OR CONTAINS(c.note, @search, true))";
        if (excludedIds.Count > 0) sql += " AND NOT ARRAY_CONTAINS(@excludedIds, c.id)";
        var query = new QueryDefinition(sql + suffix);
        if (completed is not null) query.WithParameter("@completed", completed.Value);
        if (search is not null) query.WithParameter("@search", search);
        if (excludedIds.Count > 0) query.WithParameter("@excludedIds", excludedIds);
        return query;
    }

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
