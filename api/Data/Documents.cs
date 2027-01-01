using System.Text.Json.Serialization;

namespace TodoApi.Data;

public abstract class Document
{
    public required string Id { get; set; }

    /// <summary>Partition key: the user id for private documents, the list id for lists and tasks.</summary>
    public required string Pk { get; set; }

    public abstract string Type { get; }

    [JsonPropertyName("_etag"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ETag { get; set; }
}

/// <summary>One per user. Holds the whole sidebar layout; array order is display order.</summary>
public sealed class ProfileDocument : Document
{
    public const string DocumentId = "profile";
    public override string Type => "profile";
    public required string DefaultListId { get; set; }
    public List<Group> Groups { get; set; } = [];
    public List<ListPlacement> Lists { get; set; } = [];
}

public sealed record Group(string Id, string Name);

public sealed record ListPlacement(string ListId, string? GroupId);

public sealed class CategoryDocument : Document
{
    public override string Type => "category";
    public required string Name { get; set; }
    public required string Color { get; set; }
}

public sealed class MyDayDocument : Document
{
    public override string Type => "myDay";
    public required string TaskId { get; set; }
    public required DateOnly Date { get; set; }

    /// <summary>Past days are only useful for suggestions, so Cosmos DB expires them after a week.</summary>
    [JsonPropertyName("ttl")]
    public int Ttl { get; set; } = 8 * 24 * 3600;

    public static string IdFor(string taskId) => $"myday-{taskId}";
}

public sealed class ListDocument : Document
{
    public override string Type => "list";
    public required string Name { get; set; }
    public string? Icon { get; set; }
    public TaskKind DefaultTaskType { get; set; }
    public required string OwnerId { get; set; }
    public bool IsDefault { get; set; }
    public List<Member> Members { get; set; } = [];
    public string? InviteToken { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ReservedTaskOrder { get; set; }

    public bool HasMember(string userId) => Members.Any(m => m.UserId == userId);
}

public sealed record Member(string UserId, string Name, string? Email);

public enum TaskKind { Action, Deadline, Shopping }

public sealed class TaskDocument : Document
{
    public override string Type => "task";
    public string Title { get; set; } = "";
    public TaskKind TaskType { get; set; }
    public string? Quantity { get; set; }
    public string? Note { get; set; }
    public DateOnly? DueDate { get; set; }
    public bool Important { get; set; }
    public bool Completed { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string? AssigneeId { get; set; }
    public List<string> CategoryIds { get; set; } = [];
    public List<Attachment> Attachments { get; set; } = [];

    /// <summary>Set on the original while the task is being moved; it must not change any more.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PendingMove? Move { get; set; }

    /// <summary>Manual position; higher values are displayed first.</summary>
    public double Order { get; set; }
}

public sealed record PendingMove(string TargetId, DateTimeOffset StartedAt);

public sealed record Attachment(string Id, string Name, string ContentType, long Size);
