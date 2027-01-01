using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using TodoApi.Auth;
using TodoApi.Mcp;
using TodoApi.Services;

namespace TodoApi.Functions;

/// <summary>
/// HTTP endpoints. They are anonymous for the Functions host because <see cref="Run"/> authenticates every
/// request with the caller's Microsoft account. The host adds no prefix to the routes: the site calls the ones under
/// "api/", and AI assistants call <see cref="McpEndpoint.Route"/>.
/// </summary>
public sealed class Api(
    IAuthenticator authenticator,
    WorkspaceService workspaces,
    ListService lists,
    TaskService tasks,
    McpEndpoint mcp,
    ILogger<Api> logger)
{
    private const AuthorizationLevel Anonymous = AuthorizationLevel.Anonymous;

    [Function("GetWorkspace")]
    public Task<IActionResult> GetWorkspace([HttpTrigger(Anonymous, "get", Route = "api/workspace")] HttpRequest req) =>
        Run(req, workspaces.GetAsync);

    [Function("ArrangeSidebar")]
    public Task<IActionResult> ArrangeSidebar([HttpTrigger(Anonymous, "put", Route = "api/sidebar")] HttpRequest req) =>
        Run<SidebarRequest>(req, workspaces.ArrangeSidebarAsync);

    [Function("CreateGroup")]
    public Task<IActionResult> CreateGroup([HttpTrigger(Anonymous, "post", Route = "api/groups")] HttpRequest req) =>
        Run<GroupRequest, object>(req, async (user, body) => await workspaces.CreateGroupAsync(user, body));

    [Function("RenameGroup")]
    public Task<IActionResult> RenameGroup(
        [HttpTrigger(Anonymous, "put", Route = "api/groups/{groupId}")] HttpRequest req, string groupId) =>
        Run<GroupRequest, object>(req, async (user, body) => await workspaces.RenameGroupAsync(user, groupId, body));

    [Function("DeleteGroup")]
    public Task<IActionResult> DeleteGroup(
        [HttpTrigger(Anonymous, "delete", Route = "api/groups/{groupId}")] HttpRequest req, string groupId) =>
        Run(req, user => workspaces.DeleteGroupAsync(user, groupId));

    [Function("CreateCategory")]
    public Task<IActionResult> CreateCategory([HttpTrigger(Anonymous, "post", Route = "api/categories")] HttpRequest req) =>
        Run<CategoryRequest, object>(req, async (user, body) => await workspaces.CreateCategoryAsync(user, body));

    [Function("UpdateCategory")]
    public Task<IActionResult> UpdateCategory(
        [HttpTrigger(Anonymous, "put", Route = "api/categories/{categoryId}")] HttpRequest req, string categoryId) =>
        Run<CategoryRequest, object>(req, async (user, body) => await workspaces.UpdateCategoryAsync(user, categoryId, body));

    [Function("DeleteCategory")]
    public Task<IActionResult> DeleteCategory(
        [HttpTrigger(Anonymous, "delete", Route = "api/categories/{categoryId}")] HttpRequest req, string categoryId) =>
        Run(req, user => workspaces.DeleteCategoryAsync(user, categoryId));

    [Function("AddToMyDay")]
    public Task<IActionResult> AddToMyDay(
        [HttpTrigger(Anonymous, "put", Route = "api/myday/{taskId}")] HttpRequest req, string taskId) =>
        Run<MyDayRequest, object>(req, async (user, body) => await workspaces.AddToMyDayAsync(user, taskId, body));

    [Function("RemoveFromMyDay")]
    public Task<IActionResult> RemoveFromMyDay(
        [HttpTrigger(Anonymous, "delete", Route = "api/myday/{taskId}")] HttpRequest req, string taskId) =>
        Run(req, user => workspaces.RemoveFromMyDayAsync(user, taskId));

    [Function("CreateList")]
    public Task<IActionResult> CreateList([HttpTrigger(Anonymous, "post", Route = "api/lists")] HttpRequest req) =>
        Run<CreateListRequest, object>(req, async (user, body) => await lists.CreateAsync(user, body));

    [Function("UpdateList")]
    public Task<IActionResult> UpdateList(
        [HttpTrigger(Anonymous, "put", Route = "api/lists/{listId}")] HttpRequest req, string listId) =>
        Run<UpdateListRequest, object>(req, async (user, body) => await lists.UpdateAsync(user, listId, body));

    [Function("DeleteList")]
    public Task<IActionResult> DeleteList(
        [HttpTrigger(Anonymous, "delete", Route = "api/lists/{listId}")] HttpRequest req, string listId) =>
        Run(req, user => lists.DeleteAsync(user, listId));

    [Function("CreateInvite")]
    public Task<IActionResult> CreateInvite(
        [HttpTrigger(Anonymous, "post", Route = "api/lists/{listId}/invite")] HttpRequest req, string listId) =>
        Run(req, user => lists.InviteAsync(user, listId));

    [Function("RevokeInvite")]
    public Task<IActionResult> RevokeInvite(
        [HttpTrigger(Anonymous, "delete", Route = "api/lists/{listId}/invite")] HttpRequest req, string listId) =>
        Run(req, user => lists.RevokeInviteAsync(user, listId));

    [Function("RemoveMember")]
    public Task<IActionResult> RemoveMember(
        [HttpTrigger(Anonymous, "delete", Route = "api/lists/{listId}/members/{memberId}")] HttpRequest req,
        string listId, string memberId) =>
        Run(req, user => lists.RemoveMemberAsync(user, listId, memberId));

    [Function("PreviewInvite")]
    public Task<IActionResult> PreviewInvite([HttpTrigger(Anonymous, "post", Route = "api/join/preview")] HttpRequest req) =>
        Run<JoinRequest, object>(req, async (user, body) => await lists.PreviewInviteAsync(user, body));

    [Function("Join")]
    public Task<IActionResult> Join([HttpTrigger(Anonymous, "post", Route = "api/join")] HttpRequest req) =>
        Run<JoinRequest, object>(req, async (user, body) => await lists.JoinAsync(user, body));

    [Function("CreateTask")]
    public Task<IActionResult> CreateTask([HttpTrigger(Anonymous, "post", Route = "api/tasks")] HttpRequest req) =>
        Run<JsonElement, object>(req, async (user, body) => await tasks.CreateAsync(user, body));

    [Function("UpdateTask")]
    public Task<IActionResult> UpdateTask(
        [HttpTrigger(Anonymous, "patch", Route = "api/lists/{listId}/tasks/{taskId}")] HttpRequest req,
        string listId, string taskId) =>
        Run<JsonElement, object>(req, async (user, body) => await tasks.UpdateAsync(user, listId, taskId, body));

    [Function("DeleteTask")]
    public Task<IActionResult> DeleteTask(
        [HttpTrigger(Anonymous, "delete", Route = "api/lists/{listId}/tasks/{taskId}")] HttpRequest req,
        string listId, string taskId) =>
        Run(req, user => tasks.DeleteAsync(user, listId, taskId));

    [Function("MoveTask")]
    public Task<IActionResult> MoveTask(
        [HttpTrigger(Anonymous, "post", Route = "api/lists/{listId}/tasks/{taskId}/move")] HttpRequest req,
        string listId, string taskId) =>
        Run<MoveTaskRequest, object>(req, async (user, body) => await tasks.MoveAsync(user, listId, taskId, body));

    /// <summary>The request body is the raw file; its name is in the query string.</summary>
    [Function("AddAttachment")]
    public Task<IActionResult> AddAttachment(
        [HttpTrigger(Anonymous, "post", Route = "api/lists/{listId}/tasks/{taskId}/attachments")] HttpRequest req,
        string listId, string taskId) =>
        Run(req, user => tasks.AttachAsync(user, listId, taskId, req.Query["name"], req.ContentType, req.Body));

    [Function("GetAttachment")]
    public Task<IActionResult> GetAttachment(
        [HttpTrigger(Anonymous, "get", Route = "api/lists/{listId}/tasks/{taskId}/attachments/{attachmentId}")] HttpRequest req,
        string listId, string taskId, string attachmentId) =>
        Handle(req, async user =>
        {
            var (attachment, content) = await tasks.OpenAttachmentAsync(user, listId, taskId, attachmentId);
            req.HttpContext.Response.Headers.XContentTypeOptions = "nosniff";
            return new FileStreamResult(content, attachment.ContentType) { FileDownloadName = attachment.Name };
        });

    [Function("DeleteAttachment")]
    public Task<IActionResult> DeleteAttachment(
        [HttpTrigger(Anonymous, "delete", Route = "api/lists/{listId}/tasks/{taskId}/attachments/{attachmentId}")] HttpRequest req,
        string listId, string taskId, string attachmentId) =>
        Run(req, user => tasks.DetachAsync(user, listId, taskId, attachmentId));

    /// <summary>Most of the same features, as tools for AI assistants. See <see cref="TodoTools"/>.</summary>
    [Function("Mcp")]
    public async Task<IActionResult> Mcp([HttpTrigger(Anonymous, "get", "post", Route = McpEndpoint.Route)] HttpRequest req)
    {
        var result = await Handle(req, async user =>
        {
            await mcp.HandleAsync(req.HttpContext, user);
            return new EmptyResult();
        });
        if (result is ContentResult { StatusCode: 401 })
        {
            req.HttpContext.Response.Headers.WWWAuthenticate = mcp.Challenge;
        }

        return result;
    }

    [Function("GetMcpMetadata")]
    public IActionResult GetMcpMetadata([HttpTrigger(Anonymous, "get", Route = McpEndpoint.MetadataRoute)] HttpRequest req) =>
        mcp.Metadata is { } metadata ? ToJson(metadata) : new NotFoundResult();

    private Task<IActionResult> Run(HttpRequest req, Func<CurrentUser, Task> action) =>
        Handle(req, async user =>
        {
            await action(user);
            return new NoContentResult();
        });

    private Task<IActionResult> Run<TResult>(HttpRequest req, Func<CurrentUser, Task<TResult>> action) =>
        Handle(req, async user => ToJson(await action(user)));

    private Task<IActionResult> Run<TBody>(HttpRequest req, Func<CurrentUser, TBody, Task> action) =>
        Handle(req, async user =>
        {
            await action(user, await ReadBodyAsync<TBody>(req));
            return new NoContentResult();
        });

    private Task<IActionResult> Run<TBody, TResult>(HttpRequest req, Func<CurrentUser, TBody, Task<TResult>> action) =>
        Handle(req, async user => ToJson(await action(user, await ReadBodyAsync<TBody>(req))));

    private async Task<IActionResult> Handle(HttpRequest req, Func<CurrentUser, Task<IActionResult>> action)
    {
        req.HttpContext.Response.Headers.CacheControl = "no-store";
        try
        {
            return await action(await authenticator.AuthenticateAsync(req.Headers.Authorization));
        }
        catch (Exception e)
        {
            if (ApiException.From(e) is { } known)
            {
                if (e is CosmosException)
                {
                    logger.LogWarning("Cosmos DB throughput exceeded");
                }

                return ToJson(new { known.Code, known.Message }, known.Status);
            }

            logger.LogError(e, "Unhandled error on {Method} {Path}", req.Method, req.Path);
            return ToJson(new { Code = "internal_error", Message = "Something went wrong." }, 500);
        }
    }

    private static async Task<T> ReadBodyAsync<T>(HttpRequest req)
    {
        try
        {
            return await JsonSerializer.DeserializeAsync<T>(req.Body, Json.Options)
                ?? throw ApiException.BadRequest("The body is required.");
        }
        catch (JsonException)
        {
            throw ApiException.BadRequest("The body is not valid JSON.");
        }
    }

    private static ContentResult ToJson<T>(T value, int status = 200) => new()
    {
        StatusCode = status,
        ContentType = "application/json; charset=utf-8",
        Content = JsonSerializer.Serialize(value, Json.Options),
    };
}
