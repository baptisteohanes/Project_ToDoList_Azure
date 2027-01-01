using System.Net;
using Microsoft.Azure.Cosmos;
using TodoApi.Data;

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

    /// <summary>Translates the failures that callers can act on. Returns null for unexpected ones.</summary>
    public static ApiException? From(Exception e) => e switch
    {
        ApiException known => known,
        ConcurrencyException => new(409, "conflict", "The item was changed by someone else. Try again."),
        CosmosException { StatusCode: HttpStatusCode.TooManyRequests } =>
            new(503, "busy", "The service is busy. Try again in a moment."),
        _ => null,
    };
}
