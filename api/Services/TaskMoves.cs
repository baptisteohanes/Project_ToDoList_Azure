using TodoApi.Data;

namespace TodoApi.Services;

/// <summary>
/// A task lives in the partition of its list, so moving it means copying it and deleting the original, which
/// Cosmos DB cannot do atomically. The original is first marked with its destination. From then on it is frozen:
/// a competing change, move or deletion gets a conflict. A move that was interrupted is completed later.
/// </summary>
internal static class TaskMoves
{
    // Far longer than a move takes, so that only abandoned ones are resumed.
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(1);

    public static bool IsMoveInterrupted(this TaskDocument task, DateTimeOffset now) =>
        task.Move is not null && now - task.Move.StartedAt > Timeout;

    /// <exception cref="ConcurrencyException">The task is being moved.</exception>
    public static async Task RejectMovingAsync(this IDocumentStore store, TaskDocument task, DateTimeOffset now)
    {
        if (task.Move is null)
        {
            return;
        }

        if (task.IsMoveInterrupted(now))
        {
            await store.FinishMoveAsync(task);
        }

        throw new ConcurrencyException();
    }

    /// <summary>Completes the move of a marked task. Returns null, leaving it in place, if the target list is gone.</summary>
    public static async Task<TaskDocument?> FinishMoveAsync(this IDocumentStore store, TaskDocument task)
    {
        var sourceId = task.Pk;
        var targetId = task.Move!.TargetId;
        var target = await store.ReadAsync<ListDocument>(Collection.Lists, targetId, targetId);
        if (target is null)
        {
            await store.MutateAsync<TaskDocument>(Collection.Lists, sourceId, task.Id, t => t.Move = null);
            return null;
        }

        task.Pk = targetId;
        task.Move = null;
        task.ETag = null;
        if (task.AssigneeId is not null && !target.HasMember(task.AssigneeId))
        {
            task.AssigneeId = null;
        }

        TaskDocument? moved;
        try
        {
            moved = await store.CreateAsync(Collection.Lists, task);
        }
        catch (ConcurrencyException)
        {
            // Already copied before the interruption.
            moved = await store.ReadAsync<TaskDocument>(Collection.Lists, targetId, task.Id);
        }

        await store.DeleteAsync(Collection.Lists, sourceId, task.Id);
        return moved;
    }
}
