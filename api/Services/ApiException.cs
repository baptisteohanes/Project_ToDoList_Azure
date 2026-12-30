namespace TodoApi.Services;

/// <summary>An expected failure, reported to the caller as is.</summary>
public sealed class ApiException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    public static ApiException BadRequest(string message) => new(400, "invalid_request", message);
    public static ApiException Unauthorized() => new(401, "unauthorized", "Sign in to continue.");
    public static ApiException Forbidden(string message) => new(403, "forbidden", message);
    public static ApiException NotFound(string what) => new(404, "not_found", $"{what} not found.");
    public static ApiException LimitReached(string message) => new(409, "limit_reached", message);
}
