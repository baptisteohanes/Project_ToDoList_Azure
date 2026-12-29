using System.Text.RegularExpressions;

namespace TodoApi.Services;

internal static partial class Validate
{
    public static string Text(string? value, string field, int maxLength)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            throw ApiException.BadRequest($"'{field}' is required.");
        }

        return text.Length <= maxLength
            ? text
            : throw ApiException.BadRequest($"'{field}' is limited to {maxLength} characters.");
    }

    public static string? OptionalText(string? value, string field, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : Text(value, field, maxLength);

    public static string Color(string? value) =>
        value is not null && Colors.Contains(value)
            ? value
            : throw ApiException.BadRequest($"'color' must be one of: {string.Join(", ", Colors)}.");

    public static string ContentType(string? value) =>
        value is { Length: <= 100 } && MediaType().IsMatch(value) ? value.ToLowerInvariant() : "application/octet-stream";

    public static string FileName(string? value)
    {
        var name = new string([.. (value ?? "").Split('/', '\\')[^1].Where(c => !char.IsControl(c))]).Trim();
        return Text(name, "name", 200);
    }

    private static readonly string[] Colors =
        ["red", "orange", "yellow", "green", "teal", "blue", "purple", "pink", "brown", "gray"];

    [GeneratedRegex(@"^[\w.+-]+/[\w.+-]+$")]
    private static partial Regex MediaType();
}
