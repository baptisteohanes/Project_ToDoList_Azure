using System.Globalization;
using System.Text.Json;
using TodoApi.Auth;
using TodoApi.Data;

namespace TodoApi.Services;

public sealed class TaskService(
    IDocumentStore store, IFileStore files, WorkspaceService workspaces, TimeProvider clock)
{
    public const int MaxFileSize = 10 * 1024 * 1024;
    private const int MaxAttachments = 10;

    // Newest first by default. Measured from a recent date to keep precision for the
    // fractional positions produced when tasks are reordered by hand.
    private static readonly DateTimeOffset OrderEpoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static string PathOf(string taskId, string attachmentId) => $"{taskId}/{attachmentId}";

    public async Task<double[]> ReserveOrdersAsync(CurrentUser user, string? listId, int count)
    {
        listId ??= (await workspaces.GetProfileAsync(user)).DefaultListId;
        await store.RequireListAsync(user, listId);
        var max = await store.MaxTaskOrderAsync(listId);
        double[] orders = [];
        _ = await store.MutateAsync<ListDocument>(Collection.Lists, listId, listId, list =>
        {
            if (!list.HasMember(user.Id)) throw ApiException.NotFound("List");
            var order = max is null && list.ReservedTaskOrder is null
                ? (clock.GetUtcNow() - OrderEpoch).TotalMilliseconds - 1000
                : Math.Max(max ?? double.MinValue, list.ReservedTaskOrder ?? double.MinValue);
            orders = new double[count];
            for (var i = count - 1; i >= 0; i--)
            {
                var increment = Math.Max(1000, (Math.BitIncrement(order) - order) * 1024);
                var next = order + increment;
                var midpoint = (order + next) / 2;
                if (!double.IsFinite(next) || !double.IsFinite(midpoint) || midpoint <= order || midpoint >= next)
                    throw ApiException.BadRequest("No reorderable task order is available above the existing tasks.");
                orders[i] = next;
                order = next;
            }
            list.ReservedTaskOrder = order;
        }) ?? throw ApiException.NotFound("List");
        return orders;
    }

    /// <summary>Creates a task from the same fields as <see cref="UpdateAsync"/>, in the default list if none is given.</summary>
    public async Task<TaskDto> CreateAsync(CurrentUser user, JsonElement body)
    {
        RequireObject(body);
        var listId = HasValue(body, "listId")
            ? Validate.Text(AsString(body.GetProperty("listId"), "listId"), "listId", 100)
            : (await workspaces.GetProfileAsync(user)).DefaultListId;
        var list = await store.RequireListAsync(user, listId);

        var now = clock.GetUtcNow();
        var task = new TaskDocument
        {
            Id = WorkspaceService.NewId(),
            Pk = listId,
            CreatedAt = now,
            CreatedBy = user.Id,
            TaskType = list.DefaultTaskType,
            Order = (now - OrderEpoch).TotalMilliseconds,
        };

        // Without a date yet, a task added to a "deadline" list starts as a plain action.
        if (task.TaskType == TaskKind.Deadline && !HasValue(body, "dueDate"))
        {
            task.TaskType = TaskKind.Action;
        }

        var fields = body.EnumerateObject().Where(p => p.Name != "listId").ToList();
        Apply(task, fields, list, await OwnCategoryIdsAsync(user, fields), now);
        Validate.Text(task.Title, "title", 500);
        return TaskDto.From(await store.CreateAsync(Collection.Lists, task));
    }

    /// <summary>Changes only the fields present in <paramref name="body"/>, so simultaneous edits of different fields merge.</summary>
    public async Task<TaskDto> UpdateAsync(CurrentUser user, string listId, string taskId, JsonElement body)
    {
        RequireObject(body);
        var list = await store.RequireListAsync(user, listId);
        var fields = body.EnumerateObject().ToList();
        var ownCategoryIds = await OwnCategoryIdsAsync(user, fields);
        return TaskDto.From(await store.MutateTaskAsync(
            listId, taskId, clock.GetUtcNow(), task => Apply(task, fields, list, ownCategoryIds, clock.GetUtcNow())));
    }

    /// <summary>Moves a task to the partition of another list. See <see cref="TaskMoves"/>.</summary>
    public async Task<TaskDto> MoveAsync(CurrentUser user, string listId, string taskId, MoveTaskRequest request)
    {
        var targetId = Validate.Text(request.ListId, "listId", 100);
        await store.RequireListAsync(user, listId);
        await store.RequireListAsync(user, targetId);
        if (targetId == listId)
        {
            return TaskDto.From(await store.RequireTaskAsync(listId, taskId));
        }

        var claimed = await store.MutateTaskAsync(
            listId, taskId, clock.GetUtcNow(), task => task.Move = new(targetId, clock.GetUtcNow()));
        return TaskDto.From(await store.FinishMoveAsync(claimed) ?? throw ApiException.NotFound("List"));
    }

    public async Task DeleteAsync(CurrentUser user, string listId, string taskId)
    {
        await store.RequireListAsync(user, listId);
        await RemoveAsync(listId, taskId);
        await workspaces.RemoveFromMyDayAsync(user, taskId);
    }

    /// <summary>Deletes a task, then its files: only once it is certain that the task did not move elsewhere with them.</summary>
    internal async Task RemoveAsync(string listId, string taskId)
    {
        while (true)
        {
            var task = await store.RequireTaskAsync(listId, taskId);
            await store.RejectMovingAsync(task, clock.GetUtcNow());
            try
            {
                await store.DeleteAsync(Collection.Lists, listId, taskId, task.ETag);
            }
            catch (ConcurrencyException)
            {
                continue;
            }

            foreach (var attachment in task.Attachments)
            {
                await files.DeleteAsync(PathOf(taskId, attachment.Id));
            }

            return;
        }
    }

    public async Task<TaskDto> AttachAsync(
        CurrentUser user, string listId, string taskId, string? name, string? contentType, Stream content)
    {
        await store.RequireListAsync(user, listId);
        EnsureRoomForAttachment(await store.RequireTaskAsync(listId, taskId));
        var fileName = Validate.FileName(name);
        var mediaType = Validate.ContentType(contentType);

        using var buffer = await ReadLimitedAsync(content);
        var attachment = new Attachment(WorkspaceService.NewId(), fileName, mediaType, buffer.Length);
        var path = PathOf(taskId, attachment.Id);
        await files.SaveAsync(path, buffer, mediaType);
        try
        {
            return TaskDto.From(await store.MutateTaskAsync(listId, taskId, clock.GetUtcNow(), task =>
            {
                EnsureRoomForAttachment(task);
                task.Attachments.Add(attachment);
            }));
        }
        catch
        {
            await files.DeleteAsync(path);
            throw;
        }
    }

    public async Task<(Attachment Attachment, Stream Content)> OpenAttachmentAsync(
        CurrentUser user, string listId, string taskId, string attachmentId)
    {
        await store.RequireListAsync(user, listId);
        var task = await store.RequireTaskAsync(listId, taskId);
        var attachment = task.Attachments.Find(a => a.Id == attachmentId) ?? throw ApiException.NotFound("File");
        var content = await files.OpenAsync(PathOf(taskId, attachmentId)) ?? throw ApiException.NotFound("File");
        return (attachment, content);
    }

    public async Task<TaskDto> DetachAsync(CurrentUser user, string listId, string taskId, string attachmentId)
    {
        await store.RequireListAsync(user, listId);
        var updated = await store.MutateTaskAsync(listId, taskId, clock.GetUtcNow(), task =>
        {
            if (task.Attachments.RemoveAll(a => a.Id == attachmentId) == 0)
            {
                throw ApiException.NotFound("File");
            }
        });
        await files.DeleteAsync(PathOf(taskId, attachmentId));
        return TaskDto.From(updated);
    }

    private static void Apply(
        TaskDocument task, List<JsonProperty> fields, ListDocument list, HashSet<string> ownCategoryIds, DateTimeOffset now)
    {
        foreach (var field in fields)
        {
            var value = field.Value;
            switch (field.Name)
            {
                case "title":
                    task.Title = Validate.Text(AsString(value, "title"), "title", 500);
                    break;
                case "note":
                    task.Note = Validate.OptionalText(AsString(value, "note"), "note", 20_000);
                    break;
                case "quantity":
                    task.Quantity = Validate.OptionalText(AsString(value, "quantity"), "quantity", 50);
                    break;
                case "taskType":
                    task.TaskType = AsTaskKind(value);
                    break;
                case "dueDate":
                    task.DueDate = AsDate(value);
                    break;
                case "important":
                    task.Important = AsBoolean(value, "important");
                    break;
                case "completed":
                    task.Completed = AsBoolean(value, "completed");
                    task.CompletedAt = task.Completed ? task.CompletedAt ?? now : null;
                    break;
                case "assigneeId":
                    var assignee = AsString(value, "assigneeId");
                    task.AssigneeId = assignee is null || list.HasMember(assignee)
                        ? assignee
                        : throw ApiException.BadRequest("Tasks can only be assigned to members of the list.");
                    break;
                case "categoryIds":
                    task.CategoryIds = AsCategoryIds(value, task, ownCategoryIds);
                    break;
                case "order":
                    task.Order = value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var order) && double.IsFinite(order)
                        ? order
                        : throw ApiException.BadRequest("'order' must be a number.");
                    break;
                default:
                    throw ApiException.BadRequest($"Unknown field '{field.Name}'.");
            }
        }

        if (task.TaskType == TaskKind.Deadline && task.DueDate is null)
        {
            throw ApiException.BadRequest("A task with a deadline needs a due date.");
        }
    }

    /// <summary>Accepts the user's own categories, plus those other members already put on the task.</summary>
    private static List<string> AsCategoryIds(JsonElement value, TaskDocument task, HashSet<string> ownCategoryIds)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 20)
        {
            throw ApiException.BadRequest("'categoryIds' must be an array of up to 20 ids.");
        }

        var ids = value.EnumerateArray().Select(v => AsString(v, "categoryIds") ?? "").Distinct().ToList();
        return ids.All(id => ownCategoryIds.Contains(id) || task.CategoryIds.Contains(id))
            ? ids
            : throw ApiException.BadRequest("Unknown category.");
    }

    private async Task<HashSet<string>> OwnCategoryIdsAsync(CurrentUser user, List<JsonProperty> fields) =>
        fields.Any(f => f.Name == "categoryIds")
            ? [.. (await store.QueryAsync<CategoryDocument>(Collection.Users, "category", [user.Id])).Select(c => c.Id)]
            : [];

    private static void EnsureRoomForAttachment(TaskDocument task)
    {
        if (task.Attachments.Count >= MaxAttachments)
        {
            throw ApiException.LimitReached($"A task can have up to {MaxAttachments} files.");
        }
    }

    private static async Task<MemoryStream> ReadLimitedAsync(Stream content)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > MaxFileSize)
            {
                throw new ApiException(413, "file_too_large", $"Files are limited to {MaxFileSize / 1024 / 1024} MB.");
            }

            buffer.Write(chunk, 0, read);
        }

        if (buffer.Length == 0)
        {
            throw ApiException.BadRequest("The file is empty.");
        }

        buffer.Position = 0;
        return buffer;
    }

    private static void RequireObject(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            throw ApiException.BadRequest("The body must be a JSON object.");
        }
    }

    private static bool HasValue(JsonElement body, string name) =>
        body.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;

    private static string? AsString(JsonElement value, string field) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        _ => throw ApiException.BadRequest($"'{field}' must be a string."),
    };

    private static bool AsBoolean(JsonElement value, string field) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => throw ApiException.BadRequest($"'{field}' must be true or false."),
    };

    private static DateOnly? AsDate(JsonElement value)
    {
        var text = AsString(value, "dueDate");
        if (text is null)
        {
            return null;
        }

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw ApiException.BadRequest("'dueDate' must use the yyyy-MM-dd format.");
    }

    private static TaskKind AsTaskKind(JsonElement value) => AsString(value, "taskType") switch
    {
        "action" => TaskKind.Action,
        "deadline" => TaskKind.Deadline,
        "shopping" => TaskKind.Shopping,
        _ => throw ApiException.BadRequest("'taskType' must be action, deadline or shopping."),
    };
}
