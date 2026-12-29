using TodoApi.Auth;
using TodoApi.Data;

namespace TodoApi.Services;

internal static class Access
{
    /// <summary>Loads a list the user belongs to. Lists of other people are reported as missing.</summary>
    public static async Task<ListDocument> RequireListAsync(this IDocumentStore store, CurrentUser user, string listId)
    {
        var list = await store.ReadAsync<ListDocument>(Collection.Lists, listId, listId);
        return list?.HasMember(user.Id) == true ? list : throw ApiException.NotFound("List");
    }

    public static async Task<ListDocument> RequireOwnedListAsync(this IDocumentStore store, CurrentUser user, string listId)
    {
        var list = await store.RequireListAsync(user, listId);
        return list.OwnerId == user.Id ? list : throw ApiException.Forbidden("Only the owner of the list can do this.");
    }

    public static async Task<TaskDocument> RequireTaskAsync(this IDocumentStore store, string listId, string taskId)
    {
        RejectListId(listId, taskId);
        return await store.ReadAsync<TaskDocument>(Collection.Lists, listId, taskId) ?? throw ApiException.NotFound("Task");
    }

    public static async Task<TaskDocument> MutateTaskAsync(
        this IDocumentStore store, string listId, string taskId, DateTimeOffset now, Action<TaskDocument> change)
    {
        await store.RejectMovingAsync(await store.RequireTaskAsync(listId, taskId), now);
        return await store.MutateAsync<TaskDocument>(Collection.Lists, listId, taskId, task =>
        {
            // A move may have started since the check above.
            if (task.Move is not null)
            {
                throw new ConcurrencyException();
            }

            change(task);
        }) ?? throw ApiException.NotFound("Task");
    }

    // A list document shares the partition of its tasks, and must never be handled as one of them.
    private static void RejectListId(string listId, string taskId)
    {
        if (listId == taskId)
        {
            throw ApiException.NotFound("Task");
        }
    }
}
