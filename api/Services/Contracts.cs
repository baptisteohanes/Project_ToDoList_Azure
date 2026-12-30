using TodoApi.Auth;
using TodoApi.Data;

namespace TodoApi.Services;

public sealed record WorkspaceDto(
    UserDto User,
    IReadOnlyList<Group> Groups,
    IReadOnlyList<ListDto> Lists,
    IReadOnlyList<TaskDto> Tasks,
    IReadOnlyList<CategoryDto> Categories,
    IReadOnlyList<MyDayDto> MyDay);

public sealed record UserDto(string Id, string Name, string? Email)
{
    public static UserDto From(CurrentUser user) => new(user.Id, user.Name, user.Email);
}

public sealed record ListDto(
    string Id, string Name, string? Icon, TaskKind DefaultTaskType, bool IsDefault, bool IsOwner, bool HasInvite,
    string? GroupId, IReadOnlyList<Member> Members)
{
    public static ListDto From(ListDocument list, CurrentUser user, string? groupId) => new(
        list.Id, list.Name, list.Icon, list.DefaultTaskType, list.IsDefault, list.OwnerId == user.Id,
        list.OwnerId == user.Id && list.InviteToken is not null, groupId, list.Members);
}

public sealed record TaskDto(
    string Id, string ListId, string Title, TaskKind TaskType, string? Quantity, string? Note, DateOnly? DueDate,
    bool Important, bool Completed, DateTimeOffset? CompletedAt, DateTimeOffset CreatedAt, string? AssigneeId,
    IReadOnlyList<string> CategoryIds, IReadOnlyList<Attachment> Attachments, double Order)
{
    public static TaskDto From(TaskDocument task) => new(
        task.Id, task.Pk, task.Title, task.TaskType, task.Quantity, task.Note, task.DueDate, task.Important,
        task.Completed, task.CompletedAt, task.CreatedAt, task.AssigneeId, task.CategoryIds, task.Attachments, task.Order);
}

/// <param name="Editable">False for categories that another member put on a task of a shared list.</param>
public sealed record CategoryDto(string Id, string Name, string Color, bool Editable)
{
    public static CategoryDto From(CategoryDocument category, CurrentUser user) =>
        new(category.Id, category.Name, category.Color, category.Pk == user.Id);
}

public sealed record MyDayDto(string TaskId, DateOnly Date);

public sealed record GroupRequest(string? Name);

public sealed record SidebarRequest(IReadOnlyList<string>? Groups, IReadOnlyList<ListPlacement>? Lists);

public sealed record CategoryRequest(string? Name, string? Color);

public sealed record CreateListRequest(string? Name, string? Icon, string? GroupId, TaskKind DefaultTaskType);

public sealed record UpdateListRequest(string? Name, string? Icon, TaskKind DefaultTaskType);

public sealed record MoveTaskRequest(string? ListId);

public sealed record MyDayRequest(string? ListId, DateOnly? Date);

public sealed record JoinRequest(string? ListId, string? Token);

public sealed record InviteDto(string Token);

public sealed record InvitePreviewDto(string ListId, string Name, string? Icon, string OwnerName, bool AlreadyMember);
