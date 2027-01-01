using TodoApi.Auth;
using TodoApi.Data;

namespace TodoApi.Services;

/// <summary>Everything private to a user: profile, sidebar layout, categories and My Day.</summary>
public sealed class WorkspaceService(IDocumentStore store, TimeProvider clock)
{
    private const int MaxGroups = 50;
    private const int MaxCategories = 100;
    private const int LookupConcurrency = 8;

    public async Task<(int Total, IReadOnlyList<TaskDto> Tasks)> ListTasksAsync(
        CurrentUser user, string? listId, string? search, bool includeCompleted, int skip, int limit)
    {
        var profile = await GetProfileAsync(user);
        var ids = new[] { profile.DefaultListId }.Concat(profile.Lists.Select(p => p.ListId)).Distinct().ToList();
        if (listId is not null)
        {
            if (!ids.Contains(listId)) throw ApiException.NotFound("List");
            ids = [listId];
        }

        var lists = await store.QueryAsync<ListDocument>(Collection.Lists, "list", ids);
        var authorized = lists.Where(l => l.HasMember(user.Id)).Select(l => l.Id).ToHashSet();
        if (listId is not null && !authorized.Contains(listId)) throw ApiException.NotFound("List");
        var authorizedIds = ids.Where(authorized.Contains).ToArray();
        var excluded = new System.Collections.Concurrent.ConcurrentDictionary<string, List<string>>();
        await Parallel.ForEachAsync(authorizedIds, new ParallelOptions { MaxDegreeOfParallelism = LookupConcurrency }, async (id, _) =>
        {
            var duplicates = new List<string>();
            foreach (var task in await store.PendingMovesAsync(id))
            {
                if (task.IsMoveInterrupted(clock.GetUtcNow()))
                {
                    await store.FinishMoveAsync(task);
                }
                else if (authorized.Contains(task.Move!.TargetId)
                    && await store.ReadAsync<TaskDocument>(Collection.Lists, task.Move.TargetId, task.Id) is not null)
                {
                    duplicates.Add(task.Id);
                }
            }
            excluded[id] = duplicates;
        });
        search = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        skip = Math.Max(skip, 0);
        limit = Math.Clamp(limit, 1, 200);
        var states = includeCompleted ? new[] { false, true } : new[] { false };
        var partitions = authorizedIds.SelectMany(id => states.Select(completed => (id, completed))).ToArray();
        var counts = new int[partitions.Length];
        await Parallel.ForEachAsync(Enumerable.Range(0, partitions.Length),
            new ParallelOptions { MaxDegreeOfParallelism = LookupConcurrency }, async (index, _) =>
            {
                var (id, completed) = partitions[index];
                counts[index] = await store.CountTasksAsync(id, completed, search, excluded[id]);
            });
        var total = 0;
        var tasks = new List<TaskDto>();
        for (var index = 0; index < partitions.Length; index++)
        {
            var (id, completed) = partitions[index];
            var excludedIds = excluded[id];
            var count = counts[index];
            total += count;
            if (skip >= count)
            {
                skip -= count;
                continue;
            }

            if (tasks.Count < limit)
            {
                var page = await store.QueryTasksAsync(id, completed, search, skip, limit - tasks.Count, excludedIds);
                tasks.AddRange(page.Select(TaskDto.From));
            }
            skip = 0;
        }

        return (total, tasks);
    }

    public Task<WorkspaceDto> GetAsync(CurrentUser user) => GetAsync(user, true);

    public Task<WorkspaceDto> GetMetadataAsync(CurrentUser user) => GetAsync(user, false);

    private async Task<WorkspaceDto> GetAsync(CurrentUser user, bool includeTasks)
    {
        var profile = await GetProfileAsync(user);
        var placements = profile.Lists.ToDictionary(p => p.ListId, p => p.GroupId);

        // The profile only says which lists to look at; membership is decided by the list documents.
        var listsTask = store.QueryAsync<ListDocument>(Collection.Lists, "list", [profile.DefaultListId, .. placements.Keys]);
        var categoriesTask = GetCategoriesAsync(user);
        var myDayTask = store.QueryAsync<MyDayDocument>(Collection.Users, "myDay", [user.Id]);
        await Task.WhenAll(listsTask, categoriesTask, myDayTask);

        var lists = (await listsTask).Where(l => l.HasMember(user.Id)).ToDictionary(l => l.Id);
        var tasks = includeTasks ? await GetTasksAsync(lists.Keys) : [];
        var categories = await categoriesTask;

        var ownIds = categories.Select(c => c.Id).ToHashSet();
        if (!includeTasks)
        {
            await Parallel.ForEachAsync(lists.Keys, new ParallelOptions { MaxDegreeOfParallelism = LookupConcurrency }, async (id, _) =>
            {
                foreach (var task in await store.PendingMovesAsync(id))
                {
                    if (task.IsMoveInterrupted(clock.GetUtcNow())) await store.FinishMoveAsync(task);
                }
            });
        }
        var categoryIds = includeTasks
            ? tasks.SelectMany(t => t.CategoryIds)
            : await store.TaskCategoryIdsAsync(lists.Keys);
        var foreignIds = categoryIds.Where(id => !ownIds.Contains(id)).Distinct().ToList();
        if (foreignIds.Count > 0)
        {
            categories.AddRange(await store.FindCategoriesAsync(foreignIds));
        }

        return new(
            UserDto.From(user),
            profile.Groups,
            [.. new[] { profile.DefaultListId }.Concat(profile.Lists.Select(p => p.ListId))
                .Where(lists.ContainsKey)
                .Select(id => ListDto.From(lists[id], user, placements.GetValueOrDefault(id)))],
            [.. tasks.Select(TaskDto.From)],
            [.. categories.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).Select(c => CategoryDto.From(c, user))],
            [.. (await myDayTask).Select(d => new MyDayDto(d.TaskId, d.Date))]);
    }

    /// <summary>Returns the profile, creating it along with the default "Tasks" list on first use.</summary>
    public async Task<ProfileDocument> GetProfileAsync(CurrentUser user)
    {
        var existing = await ReadProfileAsync(user);
        if (existing is not null)
        {
            return existing;
        }

        // Fixed ids make concurrent first requests converge on the same documents.
        var listId = $"default-{user.Id}";
        await CreateIfMissingAsync(Collection.Lists, new ListDocument
        {
            Id = listId,
            Pk = listId,
            Name = "Tasks",
            OwnerId = user.Id,
            IsDefault = true,
            Members = [new(user.Id, user.Name, user.Email)],
        });
        await CreateIfMissingAsync(Collection.Users, new ProfileDocument
        {
            Id = ProfileDocument.DocumentId,
            Pk = user.Id,
            DefaultListId = listId,
        });
        return await ReadProfileAsync(user) ?? throw new InvalidOperationException("The profile was not created.");
    }

    public async Task<ProfileDocument> UpdateProfileAsync(CurrentUser user, Action<ProfileDocument> change)
    {
        await GetProfileAsync(user);
        return await store.MutateAsync(Collection.Users, user.Id, ProfileDocument.DocumentId, change)
            ?? throw ApiException.NotFound("Profile");
    }

    public async Task<Group> CreateGroupAsync(CurrentUser user, GroupRequest request)
    {
        var group = new Group(NewId(), Validate.Text(request.Name, "name", 100));
        await UpdateProfileAsync(user, profile =>
        {
            if (profile.Groups.Count >= MaxGroups)
            {
                throw ApiException.LimitReached($"You can have up to {MaxGroups} groups.");
            }

            profile.Groups.Add(group);
        });
        return group;
    }

    public async Task<Group> RenameGroupAsync(CurrentUser user, string groupId, GroupRequest request)
    {
        var group = new Group(groupId, Validate.Text(request.Name, "name", 100));
        await UpdateProfileAsync(user, profile =>
        {
            var index = profile.Groups.FindIndex(g => g.Id == groupId);
            if (index < 0)
            {
                throw ApiException.NotFound("Group");
            }

            profile.Groups[index] = group;
        });
        return group;
    }

    /// <summary>Removes the group only; its lists are kept, ungrouped.</summary>
    public Task DeleteGroupAsync(CurrentUser user, string groupId) => UpdateProfileAsync(user, profile =>
    {
        profile.Groups.RemoveAll(g => g.Id == groupId);
        profile.Lists = [.. profile.Lists.Select(p => p.GroupId == groupId ? p with { GroupId = null } : p)];
    });

    /// <summary>
    /// Applies a new order for groups and lists. Unknown ids are ignored and omitted ones are kept at the end,
    /// so a stale client can never drop something from the sidebar.
    /// </summary>
    public Task ArrangeSidebarAsync(CurrentUser user, SidebarRequest request) => UpdateProfileAsync(user, profile =>
    {
        var groups = profile.Groups.ToDictionary(g => g.Id);
        var orderedGroups = (request.Groups ?? [])
            .Where(id => id is not null && groups.ContainsKey(id)).Distinct().Select(id => groups[id]).ToList();
        profile.Groups = [.. orderedGroups, .. profile.Groups.Except(orderedGroups)];

        var known = profile.Lists.Select(p => p.ListId).ToHashSet();
        var orderedLists = (request.Lists ?? [])
            .Where(p => p?.ListId is not null && known.Contains(p.ListId))
            .DistinctBy(p => p.ListId)
            .Select(p => p with { GroupId = p.GroupId is not null && groups.ContainsKey(p.GroupId) ? p.GroupId : null })
            .ToList();
        var placed = orderedLists.Select(p => p.ListId).ToHashSet();
        profile.Lists = [.. orderedLists, .. profile.Lists.Where(p => !placed.Contains(p.ListId))];
    });

    public async Task<CategoryDto> CreateCategoryAsync(CurrentUser user, CategoryRequest request)
    {
        var name = Validate.Text(request.Name, "name", 50);
        var color = Validate.Color(request.Color);
        var existing = await GetCategoriesAsync(user);
        if (existing.Count >= MaxCategories)
        {
            throw ApiException.LimitReached($"You can have up to {MaxCategories} categories.");
        }

        EnsureUniqueName(existing, name);
        return CategoryDto.From(await store.CreateAsync(Collection.Users, new CategoryDocument
        {
            Id = NewId(),
            Pk = user.Id,
            Name = name,
            Color = color,
        }), user);
    }

    public async Task<CategoryDto> UpdateCategoryAsync(CurrentUser user, string categoryId, CategoryRequest request)
    {
        var name = Validate.Text(request.Name, "name", 50);
        var color = Validate.Color(request.Color);
        return await UpdateCategoryFieldsAsync(user, categoryId, name, color);
    }

    public Task<CategoryDto> UpdateCategoryPartialAsync(CurrentUser user, string categoryId, string? name, string? color) =>
        UpdateCategoryFieldsAsync(user, categoryId, name is null ? null : Validate.Text(name, "name", 50),
            color is null ? null : Validate.Color(color));

    private async Task<CategoryDto> UpdateCategoryFieldsAsync(CurrentUser user, string categoryId, string? name, string? color)
    {
        var existing = await GetCategoriesAsync(user);
        RequireOwnCategory(existing, categoryId);
        if (name is not null) EnsureUniqueName(existing.Where(c => c.Id != categoryId), name);
        var updated = await store.MutateAsync<CategoryDocument>(Collection.Users, user.Id, categoryId, category =>
        {
            if (name is not null) category.Name = name;
            if (color is not null) category.Color = color;
        });
        return CategoryDto.From(updated ?? throw ApiException.NotFound("Category"), user);
    }

    /// <summary>Tasks may keep the id; it no longer resolves, so the category disappears from them.</summary>
    public async Task DeleteCategoryAsync(CurrentUser user, string categoryId)
    {
        RequireOwnCategory(await GetCategoriesAsync(user), categoryId);
        await store.DeleteAsync(Collection.Users, user.Id, categoryId);
    }

    public async Task<MyDayDto> AddToMyDayAsync(CurrentUser user, string taskId, MyDayRequest request)
    {
        var date = request.Date ?? throw ApiException.BadRequest("'date' is required.");
        var utcToday = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        if (Math.Abs(date.DayNumber - utcToday.DayNumber) > 1)
        {
            throw ApiException.BadRequest("'date' must be today in your time zone.");
        }

        var listId = Validate.Text(request.ListId, "listId", 100);
        await store.RequireListAsync(user, listId);
        await store.RequireTaskAsync(listId, taskId);
        await store.UpsertAsync(Collection.Users, new MyDayDocument
        {
            Id = MyDayDocument.IdFor(taskId),
            Pk = user.Id,
            TaskId = taskId,
            Date = date,
        });
        return new(taskId, date);
    }

    public Task RemoveFromMyDayAsync(CurrentUser user, string taskId) =>
        store.DeleteAsync(Collection.Users, user.Id, MyDayDocument.IdFor(taskId));

    internal static string NewId() => Guid.NewGuid().ToString("N");

    private async Task<List<TaskDocument>> GetTasksAsync(IReadOnlyCollection<string> listIds)
    {
        var tasks = await store.QueryAsync<TaskDocument>(Collection.Lists, "task", listIds);
        var interrupted = tasks.Where(t => t.IsMoveInterrupted(clock.GetUtcNow())).ToList();
        if (interrupted.Count > 0)
        {
            foreach (var task in interrupted)
            {
                await store.FinishMoveAsync(task);
            }

            tasks = await store.QueryAsync<TaskDocument>(Collection.Lists, "task", listIds);
        }

        // During a move, the task briefly exists in both lists.
        return [.. tasks.OrderBy(t => t.Move is not null).DistinctBy(t => t.Id)];
    }

    private Task<List<CategoryDocument>> GetCategoriesAsync(CurrentUser user) =>
        store.QueryAsync<CategoryDocument>(Collection.Users, "category", [user.Id]);

    private static void EnsureUniqueName(IEnumerable<CategoryDocument> categories, string name)
    {
        if (categories.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ApiException(409, "duplicate_category", "You already have a category with this name.");
        }
    }

    // The partition also holds the profile and My Day entries, which must not be reachable by id here.
    private static void RequireOwnCategory(List<CategoryDocument> own, string categoryId)
    {
        if (own.All(c => c.Id != categoryId))
        {
            throw ApiException.NotFound("Category");
        }
    }

    private Task<ProfileDocument?> ReadProfileAsync(CurrentUser user) =>
        store.ReadAsync<ProfileDocument>(Collection.Users, user.Id, ProfileDocument.DocumentId);

    private async Task CreateIfMissingAsync<T>(Collection collection, T document) where T : Document
    {
        try
        {
            await store.CreateAsync(collection, document);
        }
        catch (ConcurrencyException)
        {
        }
    }
}
