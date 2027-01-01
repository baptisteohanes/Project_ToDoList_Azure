using System.Text.Json;
using TodoApi.Auth;
using TodoApi.Data;
using TodoApi.Services;
using Xunit;

namespace TodoApi.Tests;

public sealed class ServiceTests
{
    private static readonly CurrentUser Alice = new("alice", "Alice", "alice@example.com");
    private static readonly CurrentUser Bob = new("bob", "Bob", "bob@example.com");

    private readonly InMemoryStore store = new();
    private readonly InMemoryFiles files = new();
    private readonly Clock clock = new();
    private readonly WorkspaceService workspaces;
    private readonly ListService lists;
    private readonly TaskService tasks;

    public ServiceTests()
    {
        workspaces = new(store, clock);
        tasks = new(store, files, workspaces, clock);
        lists = new(store, tasks, workspaces);
    }

    [Fact]
    public async Task Task_without_a_list_goes_to_the_default_list()
    {
        var task = await tasks.CreateAsync(Alice, Body("""{"title":"Call mum"}"""));

        var workspace = await workspaces.GetAsync(Alice);
        var list = Assert.Single(workspace.Lists);
        Assert.True(list.IsDefault);
        Assert.Equal("Tasks", list.Name);
        Assert.Equal(list.Id, task.ListId);
    }

    [Fact]
    public async Task Concurrent_imports_reserve_disjoint_reorderable_ranges()
    {
        var list = await NewListAsync();
        await NewTaskAsync(list.Id);
        double[]? competing = null;
        store.BeforeNextConditionalWrite = async () => competing = await tasks.ReserveOrdersAsync(Alice, list.Id, 3);

        var reserved = await tasks.ReserveOrdersAsync(Alice, list.Id, 2);

        Assert.NotNull(competing);
        Assert.True(reserved[1] > competing[0]);
        var all = reserved.Concat(competing).OrderDescending().ToArray();
        for (var i = 0; i < all.Length - 1; i++)
        {
            var midpoint = (all[i] + all[i + 1]) / 2;
            Assert.True(midpoint > all[i + 1] && midpoint < all[i]);
        }
    }

    [Fact]
    public async Task Workspace_partition_lookups_are_bounded_and_keep_list_order()
    {
        for (var i = 0; i < 12; i++) await NewListAsync($"List {i}");
        var active = 0;
        var peak = 0;
        store.BeforePartitionLookup = async () =>
        {
            var current = Interlocked.Increment(ref active);
            int previous;
            do
            {
                previous = peak;
                if (previous >= current) break;
            } while (Interlocked.CompareExchange(ref peak, current, previous) != previous);
            await Task.Delay(20);
            Interlocked.Decrement(ref active);
        };

        var metadata = await workspaces.GetMetadataAsync(Alice);
        Assert.InRange(peak, 2, 8);
        Assert.Equal(Enumerable.Range(0, 12).Select(i => $"List {i}"), metadata.Lists.Skip(1).Select(l => l.Name));

        peak = 0;
        var page = await workspaces.ListTasksAsync(Alice, null, null, true, 0, 10);
        Assert.InRange(peak, 2, 8);
        Assert.Equal(0, page.Total);
    }

    [Fact]
    public async Task Default_list_cannot_be_deleted_or_shared()
    {
        var id = (await workspaces.GetAsync(Alice)).Lists[0].Id;

        await AssertFails(400, () => lists.DeleteAsync(Alice, id));
        await AssertFails(400, () => lists.InviteAsync(Alice, id));
    }

    [Fact]
    public async Task Lists_of_other_people_are_invisible()
    {
        var list = await NewListAsync();
        var task = await NewTaskAsync(list.Id);

        await AssertFails(404, () => tasks.UpdateAsync(Bob, list.Id, task.Id, Body("""{"title":"x"}""")));
        await AssertFails(404, () => tasks.CreateAsync(Bob, Body($$"""{"title":"x","listId":"{{list.Id}}"}""")));
        await AssertFails(404, () => tasks.DeleteAsync(Bob, list.Id, task.Id));
        await AssertFails(404, () => lists.DeleteAsync(Bob, list.Id));
        await AssertFails(404, () => workspaces.AddToMyDayAsync(Bob, task.Id, new(list.Id, Today)));
        Assert.Empty((await workspaces.GetAsync(Bob)).Tasks);
    }

    [Fact]
    public async Task Sharing_gives_access_but_not_ownership()
    {
        var list = await SharedListAsync();
        await NewTaskAsync(list.Id);

        var shared = (await workspaces.GetAsync(Bob)).Lists.Single(l => l.Id == list.Id);
        Assert.False(shared.IsOwner);
        Assert.Equal(2, shared.Members.Count);
        Assert.Single((await workspaces.GetAsync(Bob)).Tasks);
        await AssertFails(403, () => lists.DeleteAsync(Bob, list.Id));
        await AssertFails(403, () => lists.InviteAsync(Bob, list.Id));
        await AssertFails(403, () => lists.RemoveMemberAsync(Bob, list.Id, Alice.Id));
    }

    [Fact]
    public async Task Joining_requires_the_current_token()
    {
        var list = await NewListAsync();
        await AssertFails(404, () => lists.JoinAsync(Bob, new(list.Id, null)));

        var token = (await lists.InviteAsync(Alice, list.Id)).Token;
        await AssertFails(404, () => lists.JoinAsync(Bob, new(list.Id, "wrong")));

        await lists.RevokeInviteAsync(Alice, list.Id);
        await AssertFails(404, () => lists.JoinAsync(Bob, new(list.Id, token)));
    }

    [Fact]
    public async Task Removed_member_loses_access_assignments_and_the_link()
    {
        var list = await NewListAsync();
        var token = (await lists.InviteAsync(Alice, list.Id)).Token;
        await lists.JoinAsync(Bob, new(list.Id, token));
        var task = await NewTaskAsync(list.Id, ""","assigneeId":"bob" """);

        await lists.RemoveMemberAsync(Alice, list.Id, Bob.Id);

        Assert.DoesNotContain((await workspaces.GetAsync(Bob)).Lists, l => l.Id == list.Id);
        Assert.Null((await workspaces.GetAsync(Alice)).Tasks.Single(t => t.Id == task.Id).AssigneeId);
        await AssertFails(404, () => lists.JoinAsync(Bob, new(list.Id, token)));
    }

    [Fact]
    public async Task Moving_keeps_the_task_and_drops_an_assignee_outside_the_target()
    {
        var source = await SharedListAsync();
        var target = await NewListAsync("Private");
        var task = await NewTaskAsync(source.Id, ""","assigneeId":"bob","note":"keep me" """);
        await tasks.AttachAsync(Alice, source.Id, task.Id, "a.txt", "text/plain", new MemoryStream([1, 2]));

        await tasks.MoveAsync(Alice, source.Id, task.Id, new(target.Id));

        var moved = Assert.Single((await workspaces.GetAsync(Alice)).Tasks);
        Assert.Equal((task.Id, target.Id, "keep me"), (moved.Id, moved.ListId, moved.Note));
        Assert.Null(moved.AssigneeId);
        var (_, content) = await tasks.OpenAttachmentAsync(Alice, target.Id, task.Id, moved.Attachments[0].Id);
        Assert.Equal(2, content.Length);
    }

    [Fact]
    public async Task Moving_keeps_an_edit_made_at_the_same_time()
    {
        var source = await NewListAsync();
        var target = await NewListAsync("Target");
        var task = await NewTaskAsync(source.Id);
        store.BeforeNextConditionalWrite = () =>
            tasks.UpdateAsync(Alice, source.Id, task.Id, Body("""{"note":"late edit"}"""));

        await tasks.MoveAsync(Alice, source.Id, task.Id, new(target.Id));

        var moved = Assert.Single((await workspaces.GetAsync(Alice)).Tasks);
        Assert.Equal((target.Id, "late edit"), (moved.ListId, moved.Note));
    }

    [Fact]
    public async Task Competing_moves_leave_a_single_task()
    {
        var source = await NewListAsync();
        var first = await NewListAsync("First");
        var second = await NewListAsync("Second");
        var task = await NewTaskAsync(source.Id);
        store.BeforeNextConditionalWrite = () => tasks.MoveAsync(Alice, source.Id, task.Id, new(first.Id));

        await AssertFails(404, () => tasks.MoveAsync(Alice, source.Id, task.Id, new(second.Id)));

        Assert.Equal(first.Id, Assert.Single(await StoredTasksAsync(source, first, second)).Pk);
    }

    [Fact]
    public async Task Deleting_a_task_while_it_moves_keeps_its_files()
    {
        var source = await NewListAsync();
        var target = await NewListAsync("Target");
        var task = await NewTaskAsync(source.Id);
        await tasks.AttachAsync(Alice, source.Id, task.Id, "a.txt", "text/plain", new MemoryStream([1]));
        store.BeforeNextConditionalWrite = () => tasks.MoveAsync(Alice, source.Id, task.Id, new(target.Id));

        await AssertFails(404, () => tasks.DeleteAsync(Alice, source.Id, task.Id));

        Assert.Equal(target.Id, Assert.Single(await StoredTasksAsync(source, target)).Pk);
        Assert.Single(files.Files);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interrupted_move_is_completed(bool alreadyCopied)
    {
        var source = await NewListAsync();
        var target = await NewListAsync("Target");
        var task = await NewTaskAsync(source.Id);
        var original = (await store.ReadAsync<TaskDocument>(Collection.Lists, source.Id, task.Id))!;
        if (alreadyCopied)
        {
            original.Pk = target.Id;
            await store.CreateAsync(Collection.Lists, original);
            original.Pk = source.Id;
        }

        original.Move = new(target.Id, clock.GetUtcNow());
        await store.UpsertAsync(Collection.Lists, original);

        // Frozen, and shown once, while the move may still be running.
        await Assert.ThrowsAsync<ConcurrencyException>(() => tasks.UpdateAsync(Alice, source.Id, task.Id, Body("""{"note":"x"}""")));
        Assert.Single((await workspaces.GetAsync(Alice)).Tasks);

        clock.Offset = TimeSpan.FromMinutes(2);
        Assert.Equal(target.Id, Assert.Single((await workspaces.GetAsync(Alice)).Tasks).ListId);
        Assert.Null(Assert.Single(await StoredTasksAsync(source, target)).Move);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Paged_tasks_recover_interrupted_moves_and_hide_copies(bool alreadyCopied)
    {
        var source = await NewListAsync();
        var target = await NewListAsync("Target");
        var task = await NewTaskAsync(source.Id);
        var original = (await store.ReadAsync<TaskDocument>(Collection.Lists, source.Id, task.Id))!;
        if (alreadyCopied)
        {
            original.Pk = target.Id;
            await store.CreateAsync(Collection.Lists, original);
            original.Pk = source.Id;
        }
        original.Move = new(target.Id, clock.GetUtcNow());
        await store.UpsertAsync(Collection.Lists, original);

        var active = await workspaces.ListTasksAsync(Alice, null, null, false, 0, 10);
        Assert.Equal(1, active.Total);
        Assert.Single(active.Tasks);

        clock.Offset = TimeSpan.FromMinutes(2);
        var recovered = await workspaces.ListTasksAsync(Alice, null, null, false, 0, 10);
        Assert.Equal(1, recovered.Total);
        Assert.Equal(target.Id, Assert.Single(recovered.Tasks).ListId);
        Assert.Null(Assert.Single(await StoredTasksAsync(source, target)).Move);
    }

    [Fact]
    public async Task Metadata_workspace_recovers_interrupted_moves_before_projecting_categories()
    {
        var source = await SharedListAsync();
        var target = await NewListAsync("Private");
        var category = await workspaces.CreateCategoryAsync(Alice, new("Urgent", "red"));
        var task = await NewTaskAsync(source.Id, $$""","categoryIds":["{{category.Id}}"]""");
        var original = (await store.ReadAsync<TaskDocument>(Collection.Lists, source.Id, task.Id))!;
        original.Move = new(target.Id, clock.GetUtcNow());
        await store.UpsertAsync(Collection.Lists, original);
        clock.Offset = TimeSpan.FromMinutes(2);

        var workspace = await workspaces.GetMetadataAsync(Bob);

        Assert.Empty(workspace.Categories);
        Assert.Null(await store.ReadAsync<TaskDocument>(Collection.Lists, source.Id, task.Id));
        Assert.NotNull(await store.ReadAsync<TaskDocument>(Collection.Lists, target.Id, task.Id));
        Assert.Equal(0, store.FullTaskQueries);
    }

    [Fact]
    public async Task Simultaneous_edits_of_different_fields_are_merged()
    {
        var list = await NewListAsync();
        var task = await NewTaskAsync(list.Id);
        store.BeforeNextConditionalWrite = () =>
            tasks.UpdateAsync(Alice, list.Id, task.Id, Body("""{"important":true}"""));

        var updated = await tasks.UpdateAsync(Alice, list.Id, task.Id, Body("""{"note":"hello"}"""));

        Assert.True(updated.Important);
        Assert.Equal("hello", updated.Note);
    }

    [Fact]
    public async Task Completing_records_the_time_and_reopening_clears_it()
    {
        var list = await NewListAsync();
        var task = await NewTaskAsync(list.Id);

        Assert.NotNull((await tasks.UpdateAsync(Alice, list.Id, task.Id, Body("""{"completed":true}"""))).CompletedAt);
        Assert.Null((await tasks.UpdateAsync(Alice, list.Id, task.Id, Body("""{"completed":false}"""))).CompletedAt);
    }

    [Theory]
    [InlineData("""{"taskType":"deadline"}""")]
    [InlineData("""{"dueDate":"31/12/2026"}""")]
    [InlineData("""{"title":"  "}""")]
    [InlineData("""{"important":"yes"}""")]
    [InlineData("""{"assigneeId":"stranger"}""")]
    [InlineData("""{"categoryIds":["unknown"]}""")]
    [InlineData("""{"ownerId":"x"}""")]
    [InlineData("""[]""")]
    public async Task Invalid_changes_are_rejected(string body)
    {
        var list = await NewListAsync();
        var task = await NewTaskAsync(list.Id);

        await AssertFails(400, () => tasks.UpdateAsync(Alice, list.Id, task.Id, Body(body)));
    }

    [Fact]
    public async Task List_document_cannot_be_edited_as_a_task()
    {
        var list = await NewListAsync();

        await AssertFails(404, () => tasks.UpdateAsync(Alice, list.Id, list.Id, Body("""{"title":"x"}""")));
        await AssertFails(404, () => tasks.DeleteAsync(Alice, list.Id, list.Id));
    }

    [Fact]
    public async Task Categories_are_reusable_across_lists_and_visible_to_members()
    {
        var shared = await SharedListAsync();
        var other = await NewListAsync("Other");
        var category = await workspaces.CreateCategoryAsync(Alice, new("Urgent", "red"));
        var extra = $$""","categoryIds":["{{category.Id}}"]""";
        var task = await NewTaskAsync(shared.Id, extra);
        await NewTaskAsync(other.Id, extra);

        var seen = Assert.Single((await workspaces.GetAsync(Bob)).Categories);
        Assert.Equal(("Urgent", false), (seen.Name, seen.Editable));
        await AssertFails(404, () => workspaces.UpdateCategoryAsync(Bob, category.Id, new("Mine", "blue")));

        // Bob may keep Alice's category on the task, but cannot spread it elsewhere.
        await tasks.UpdateAsync(Bob, shared.Id, task.Id, Body($$"""{"categoryIds":["{{category.Id}}"]}"""));
        await AssertFails(400, () => tasks.CreateAsync(Bob, Body($$"""{"title":"x","categoryIds":["{{category.Id}}"]}""")));
    }

    [Fact]
    public async Task Metadata_workspace_projects_categories_only_from_accessible_lists()
    {
        var shared = await SharedListAsync();
        var other = await NewListAsync("Private");
        var visible = await workspaces.CreateCategoryAsync(Alice, new("Visible", "red"));
        var hidden = await workspaces.CreateCategoryAsync(Alice, new("Hidden", "blue"));
        await NewTaskAsync(shared.Id, $$""","categoryIds":["{{visible.Id}}"]""");
        await NewTaskAsync(other.Id, $$""","categoryIds":["{{hidden.Id}}"]""");

        var workspace = await workspaces.GetMetadataAsync(Bob);

        Assert.Equal(0, store.FullTaskQueries);
        Assert.Empty(workspace.Tasks);
        var category = Assert.Single(workspace.Categories);
        Assert.Equal(visible.Id, category.Id);
        Assert.False(category.Editable);
    }

    [Fact]
    public async Task Task_pages_use_id_to_break_order_ties()
    {
        var created = new List<TaskDto>();
        for (var i = 0; i < 4; i++)
            created.Add(await tasks.CreateAsync(Alice, Body("""{"title":"Same","order":123}""")));

        var pageIds = new List<string>();
        for (var skip = 0; skip < created.Count; skip++)
        {
            var page = await workspaces.ListTasksAsync(Alice, created[0].ListId, null, false, skip, 1);
            Assert.Equal(created.Count, page.Total);
            pageIds.Add(Assert.Single(page.Tasks).Id);
        }

        Assert.Equal(created.Select(t => t.Id).Order(StringComparer.Ordinal), pageIds);
    }

    [Fact]
    public async Task Partial_list_and_category_updates_keep_concurrent_changes()
    {
        var list = await lists.CreateAsync(Alice, new("Food", "🍎", null, TaskKind.Action));
        var category = await workspaces.CreateCategoryAsync(Alice, new("Old", "red"));
        store.BeforeNextConditionalWrite = async () =>
        {
            await store.MutateAsync<ListDocument>(Collection.Lists, list.Id, list.Id, l =>
            {
                l.Icon = "🍇";
                l.DefaultTaskType = TaskKind.Shopping;
            });
        };
        var updatedList = await lists.UpdatePartialAsync(Alice, list.Id, "New", null, null);
        Assert.Equal(("New", "🍇", TaskKind.Shopping), (updatedList.Name, updatedList.Icon, updatedList.DefaultTaskType));

        store.BeforeNextConditionalWrite = async () =>
            await store.MutateAsync<CategoryDocument>(Collection.Users, Alice.Id, category.Id, c => c.Name = "Concurrent");
        var updatedCategory = await workspaces.UpdateCategoryPartialAsync(Alice, category.Id, null, "blue");
        Assert.Equal(("Concurrent", "blue"), (updatedCategory.Name, updatedCategory.Color));
    }

    [Fact]
    public async Task Task_pages_use_only_authorized_partitions_and_keep_list_order()
    {
        var shared = await SharedListAsync();
        var other = await NewListAsync("Other");
        await NewTaskAsync(shared.Id, ""","title":"Shared milk" """);
        await NewTaskAsync(other.Id, ""","title":"Other milk" """);
        store.TaskQueryPartitions.Clear();

        var page = await workspaces.ListTasksAsync(Alice, shared.Id, " milk ", false, 0, 1);
        Assert.Equal(1, page.Total);
        Assert.Equal("Shared milk", Assert.Single(page.Tasks).Title);
        Assert.All(store.TaskQueryPartitions, id => Assert.Equal(shared.Id, id));

        store.TaskQueryPartitions.Clear();
        var bobPage = await workspaces.ListTasksAsync(Bob, null, "milk", true, 0, 20);
        Assert.Equal(1, bobPage.Total);
        Assert.Equal(shared.Id, Assert.Single(bobPage.Tasks).ListId);
        Assert.DoesNotContain(other.Id, store.TaskQueryPartitions);
        await AssertFails(404, () => workspaces.ListTasksAsync(Bob, other.Id, null, false, 0, 10));
    }

    [Fact]
    public async Task Profile_cannot_be_deleted_as_a_category()
    {
        await workspaces.GetAsync(Alice);
        await AssertFails(404, () => workspaces.DeleteCategoryAsync(Alice, ProfileDocument.DocumentId));
    }

    [Fact]
    public async Task Deleting_a_group_keeps_its_lists()
    {
        var group = await workspaces.CreateGroupAsync(Alice, new("Family"));
        var list = await lists.CreateAsync(Alice, new("Shopping", null, group.Id, TaskKind.Shopping));
        Assert.Equal(group.Id, list.GroupId);

        await workspaces.DeleteGroupAsync(Alice, group.Id);

        var workspace = await workspaces.GetAsync(Alice);
        Assert.Empty(workspace.Groups);
        Assert.Null(workspace.Lists.Single(l => l.Id == list.Id).GroupId);
    }

    [Fact]
    public async Task Arranging_with_stale_data_never_loses_a_list()
    {
        var a = await NewListAsync("A");
        var b = await NewListAsync("B");
        var c = await NewListAsync("C");

        await workspaces.ArrangeSidebarAsync(Alice, new(["ghost"], [new(c.Id, "ghost"), new("gone", null), new(a.Id, null)]));

        var workspace = await workspaces.GetAsync(Alice);
        Assert.Equal([c.Id, a.Id, b.Id], workspace.Lists.Skip(1).Select(l => l.Id));
        Assert.All(workspace.Lists, l => Assert.Null(l.GroupId));
    }

    [Fact]
    public async Task My_day_is_private()
    {
        var list = await SharedListAsync();
        var task = await NewTaskAsync(list.Id);

        await workspaces.AddToMyDayAsync(Alice, task.Id, new(list.Id, Today));

        Assert.Single((await workspaces.GetAsync(Alice)).MyDay);
        Assert.Empty((await workspaces.GetAsync(Bob)).MyDay);
    }

    [Fact]
    public async Task Files_are_limited_and_removed_with_their_list()
    {
        var list = await NewListAsync();
        var task = await NewTaskAsync(list.Id);
        await AssertFails(413, () => tasks.AttachAsync(
            Alice, list.Id, task.Id, "big.bin", null, new MemoryStream(new byte[TaskService.MaxFileSize + 1])));

        var updated = await tasks.AttachAsync(Alice, list.Id, task.Id, "../../photo.png", "image/png", new MemoryStream([1]));
        Assert.Equal("photo.png", updated.Attachments[0].Name);
        Assert.Single(files.Files);
        await AssertFails(404, () => tasks.OpenAttachmentAsync(Bob, list.Id, task.Id, updated.Attachments[0].Id));

        await lists.DeleteAsync(Alice, list.Id);

        Assert.Empty(files.Files);
        Assert.Empty((await workspaces.GetAsync(Alice)).Tasks);
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Offset { get; set; }

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }

    private Task<List<TaskDocument>> StoredTasksAsync(params ListDto[] within) =>
        store.QueryAsync<TaskDocument>(Collection.Lists, "task", [.. within.Select(l => l.Id)]);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static JsonElement Body(string json) => JsonDocument.Parse(json).RootElement;

    private Task<ListDto> NewListAsync(string name = "List") =>
        lists.CreateAsync(Alice, new(name, null, null, TaskKind.Action));

    private async Task<ListDto> SharedListAsync()
    {
        var list = await NewListAsync("Shared");
        var invite = await lists.InviteAsync(Alice, list.Id);
        return await lists.JoinAsync(Bob, new(list.Id, invite.Token));
    }

    private Task<TaskDto> NewTaskAsync(string listId, string extra = "") =>
        tasks.CreateAsync(Alice, Body($$"""{"title":"Task","listId":"{{listId}}"{{extra}}}"""));

    private static async Task AssertFails(int status, Func<Task> action) =>
        Assert.Equal(status, (await Assert.ThrowsAsync<ApiException>(action)).Status);
}
