using System.Security.Cryptography;
using System.Text;
using TodoApi.Auth;
using TodoApi.Data;

namespace TodoApi.Services;

public sealed class ListService(IDocumentStore store, TaskService tasks, WorkspaceService workspaces)
{
    private const int MaxLists = 200;
    private const int MaxMembers = 50;

    public async Task<ListDto> CreateAsync(CurrentUser user, CreateListRequest request)
    {
        var id = WorkspaceService.NewId();
        var list = new ListDocument
        {
            Id = id,
            Pk = id,
            Name = Validate.Text(request.Name, "name", 100),
            Icon = Validate.OptionalText(request.Icon, "icon", 16),
            DefaultTaskType = request.DefaultTaskType,
            OwnerId = user.Id,
            Members = [new(user.Id, user.Name, user.Email)],
        };

        var profile = await workspaces.GetProfileAsync(user);
        EnsureRoomForList(profile);
        if (request.GroupId is not null && profile.Groups.All(g => g.Id != request.GroupId))
        {
            throw ApiException.NotFound("Group");
        }

        await store.CreateAsync(Collection.Lists, list);
        await workspaces.UpdateProfileAsync(user, p => p.Lists.Add(new(id, request.GroupId)));
        return ListDto.From(list, user, request.GroupId);
    }

    public async Task<ListDto> UpdateAsync(CurrentUser user, string listId, UpdateListRequest request)
    {
        var name = Validate.Text(request.Name, "name", 100);
        var icon = Validate.OptionalText(request.Icon, "icon", 16);
        return await UpdateFieldsAsync(user, listId, name, icon, request.DefaultTaskType, true);
    }

    public Task<ListDto> UpdatePartialAsync(CurrentUser user, string listId, string? name, string? icon, TaskKind? defaultTaskType) =>
        UpdateFieldsAsync(user, listId, name is null ? null : Validate.Text(name, "name", 100),
            icon is null ? null : Validate.OptionalText(icon, "icon", 16), defaultTaskType, icon is not null);

    private async Task<ListDto> UpdateFieldsAsync(
        CurrentUser user, string listId, string? name, string? icon, TaskKind? defaultTaskType, bool updateIcon)
    {
        RejectDefault(await store.RequireOwnedListAsync(user, listId));
        var updated = await MutateAsync(listId, list =>
        {
            if (name is not null) list.Name = name;
            if (updateIcon) list.Icon = icon;
            if (defaultTaskType is not null) list.DefaultTaskType = defaultTaskType.Value;
        });
        return ListDto.From(updated, user, await GroupOfAsync(user, listId));
    }

    /// <summary>Deletes the list for everybody, with its tasks and files.</summary>
    public async Task DeleteAsync(CurrentUser user, string listId)
    {
        RejectDefault(await store.RequireOwnedListAsync(user, listId));

        // The list document goes last, so that a failure part-way can be retried.
        var content = await store.QueryAsync<TaskDocument>(Collection.Lists, "task", [listId]);
        await Parallel.ForEachAsync(content, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (task, _) =>
        {
            try
            {
                await tasks.RemoveAsync(listId, task.Id);
            }
            catch (ApiException e) when (e.Status == 404)
            {
                // Deleted or moved away meanwhile.
            }
        });
        await store.DeleteAsync(Collection.Lists, listId, listId);
        await ForgetAsync(user, listId);
    }

    /// <summary>Returns the current invitation, creating one if needed.</summary>
    public async Task<InviteDto> InviteAsync(CurrentUser user, string listId)
    {
        RejectDefault(await store.RequireOwnedListAsync(user, listId));
        var updated = await MutateAsync(listId, list =>
            list.InviteToken ??= Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(24)));
        return new(updated.InviteToken!);
    }

    /// <summary>Invalidates the invitation link. Existing members are kept.</summary>
    public async Task RevokeInviteAsync(CurrentUser user, string listId)
    {
        await store.RequireOwnedListAsync(user, listId);
        await MutateAsync(listId, list => list.InviteToken = null);
    }

    public async Task<InvitePreviewDto> PreviewInviteAsync(CurrentUser user, JoinRequest request)
    {
        var list = await RequireInviteAsync(request);
        var owner = list.Members.FirstOrDefault(m => m.UserId == list.OwnerId);
        return new(list.Id, list.Name, list.Icon, owner?.Name ?? "", list.HasMember(user.Id));
    }

    public async Task<ListDto> JoinAsync(CurrentUser user, JoinRequest request)
    {
        var profile = await workspaces.GetProfileAsync(user);
        var list = await RequireInviteAsync(request);
        if (!list.HasMember(user.Id))
        {
            EnsureRoomForList(profile);
            list = await MutateAsync(list.Id, l =>
            {
                RequireToken(l, request.Token);
                if (l.HasMember(user.Id))
                {
                    return;
                }

                if (l.Members.Count >= MaxMembers)
                {
                    throw ApiException.LimitReached($"A list can have up to {MaxMembers} members.");
                }

                l.Members.Add(new(user.Id, user.Name, user.Email));
            });
        }

        // Runs for existing members too, which repairs the sidebar if an earlier attempt stopped half-way.
        await workspaces.UpdateProfileAsync(user, p =>
        {
            if (p.Lists.All(x => x.ListId != list.Id))
            {
                p.Lists.Add(new(list.Id, null));
            }
        });
        return ListDto.From(list, user, await GroupOfAsync(user, list.Id));
    }

    /// <summary>Lets the owner remove a member, or a member leave.</summary>
    public async Task RemoveMemberAsync(CurrentUser user, string listId, string memberId)
    {
        var list = await store.RequireListAsync(user, listId);
        var leaving = memberId == user.Id;
        if (!leaving && list.OwnerId != user.Id)
        {
            throw ApiException.Forbidden("Only the owner of the list can remove members.");
        }

        if (memberId == list.OwnerId)
        {
            throw ApiException.BadRequest("The owner cannot leave the list. Delete it instead.");
        }

        await MutateAsync(listId, l =>
        {
            l.Members.RemoveAll(m => m.UserId == memberId);
            if (!leaving)
            {
                // Otherwise the removed member could come straight back with the same link.
                l.InviteToken = null;
            }
        });

        var content = await store.QueryAsync<TaskDocument>(Collection.Lists, "task", [listId]);
        foreach (var task in content.Where(t => t.AssigneeId == memberId))
        {
            await store.MutateAsync<TaskDocument>(Collection.Lists, listId, task.Id, t =>
                t.AssigneeId = t.AssigneeId == memberId ? null : t.AssigneeId);
        }

        if (leaving)
        {
            await ForgetAsync(user, listId);
        }
    }

    private async Task<ListDocument> RequireInviteAsync(JoinRequest request)
    {
        var listId = Validate.Text(request.ListId, "listId", 100);
        var list = await store.ReadAsync<ListDocument>(Collection.Lists, listId, listId);
        RequireToken(list, request.Token);
        return list!;
    }

    private static void RequireToken(ListDocument? list, string? token)
    {
        if (list?.InviteToken is null || token is null || !CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(list.InviteToken), Encoding.UTF8.GetBytes(token)))
        {
            throw new ApiException(404, "invite_not_found", "This invitation is no longer valid.");
        }
    }

    private static void EnsureRoomForList(ProfileDocument profile)
    {
        if (profile.Lists.Count >= MaxLists)
        {
            throw ApiException.LimitReached($"You can have up to {MaxLists} lists.");
        }
    }

    private static void RejectDefault(ListDocument list)
    {
        if (list.IsDefault)
        {
            throw ApiException.BadRequest("The default list cannot be changed, shared or deleted.");
        }
    }

    private Task<ProfileDocument> ForgetAsync(CurrentUser user, string listId) =>
        workspaces.UpdateProfileAsync(user, p => p.Lists.RemoveAll(x => x.ListId == listId));

    private async Task<string?> GroupOfAsync(CurrentUser user, string listId) =>
        (await workspaces.GetProfileAsync(user)).Lists.FirstOrDefault(p => p.ListId == listId)?.GroupId;

    private async Task<ListDocument> MutateAsync(string listId, Action<ListDocument> change) =>
        await store.MutateAsync(Collection.Lists, listId, listId, change) ?? throw ApiException.NotFound("List");
}
