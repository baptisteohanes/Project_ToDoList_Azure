using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using TodoApi.Auth;
using TodoApi.Data;
using TodoApi.Functions;
using TodoApi.Mcp;
using TodoApi.Services;
using Xunit;

namespace TodoApi.Tests;

/// <summary>Calls the MCP functions over HTTP with the client of the SDK.</summary>
public sealed class McpTests : IAsyncLifetime
{
    private const string Site = "https://func-todo.example.net";
    private const string Url = $"{Site}/mcp";

    private readonly HttpClient http = new();
    private WebApplication app = null!;

    public async Task InitializeAsync() => app = await StartAsync("client-id");

    public async Task DisposeAsync()
    {
        http.Dispose();
        await app.DisposeAsync();
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("POST")]
    public async Task Without_a_token_the_client_is_told_where_to_sign_in(string method)
    {
        var response = await http.SendAsync(new(new(method), Address(app)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var challenge = Assert.Single(response.Headers.WwwAuthenticate);
        Assert.Equal("Bearer", challenge.Scheme);
        Assert.Equal(
            $"resource_metadata=\"{Site}/.well-known/oauth-protected-resource/mcp\", scope=\"{Url}/access_as_user\"",
            challenge.Parameter);
    }

    [Fact]
    public async Task Metadata_describes_the_sign_in()
    {
        var metadata = JsonDocument.Parse(await http.GetStringAsync(MetadataAddress(app))).RootElement;

        Assert.Equal(Url, metadata.GetProperty("resource").GetString());
        Assert.Equal($"{Url}/access_as_user", metadata.GetProperty("scopes_supported")[0].GetString());
        Assert.Equal(TokenAuthenticator.McpAuthority, metadata.GetProperty("authorization_servers")[0].GetString());
    }

    [Fact]
    public async Task Metadata_is_missing_until_sign_in_is_configured()
    {
        await using var unconfigured = await StartAsync("");

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync(MetadataAddress(unconfigured))).StatusCode);
        var response = await http.PostAsync(Address(unconfigured), null);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Notifications_are_not_offered()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Address(app));
        request.Headers.Add("Authorization", "alice");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Sharing_and_files_are_not_offered()
    {
        await using var alice = await ConnectAsync("alice");

        var tools = (await alice.ListToolsAsync()).Select(t => t.Name).Order();

        Assert.Equal(
        [
            "add_to_my_day", "arrange_sidebar", "create_category", "create_group", "create_list", "create_tasks",
            "delete_category", "delete_group", "delete_list", "delete_task", "get_workspace", "list_tasks", "move_task",
            "remove_from_my_day", "rename_group", "update_category", "update_list", "update_task",
        ], tools);
    }

    [Fact]
    public async Task Tools_only_see_the_data_of_the_signed_in_user()
    {
        await using var alice = await ConnectAsync("alice");
        await using var bob = await ConnectAsync("bob");
        var list = await CallAsync(alice, "create_list", new() { ["name"] = "Private" });
        var listId = list.GetProperty("id").GetString();
        await CallAsync(alice, "create_tasks", new() { ["listId"] = listId, ["tasks"] = new[] { new { title = "Secret" } } });

        Assert.Equal("Alice", (await CallAsync(alice, "get_workspace")).GetProperty("user").GetProperty("name").GetString());
        Assert.Equal(0, ((InMemoryStore)app.Services.GetRequiredService<IDocumentStore>()).FullTaskQueries);
        Assert.Equal(1, (await CallAsync(alice, "list_tasks")).GetProperty("total").GetInt32());
        Assert.Equal(0, (await CallAsync(bob, "list_tasks")).GetProperty("total").GetInt32());
        Assert.Equal("List not found.", await FailAsync(bob, "list_tasks", new() { ["listId"] = listId }));
        Assert.Equal("List not found.", await FailAsync(bob, "delete_list", new() { ["listId"] = listId }));
    }

    [Fact]
    public async Task Move_task_preserves_notes_and_files_and_respects_list_membership()
    {
        await using var alice = await ConnectAsync("alice");
        await using var bob = await ConnectAsync("bob");
        var aliceUser = new CurrentUser("alice", "Alice", "alice@example.com");
        var bobUser = new CurrentUser("bob", "Bob", "bob@example.com");
        var listService = app.Services.GetRequiredService<ListService>();
        var taskService = app.Services.GetRequiredService<TaskService>();
        var workspaceService = app.Services.GetRequiredService<WorkspaceService>();
        var shared = await listService.CreateAsync(aliceUser, new("Shared", null, null, TaskKind.Action));
        var invite = await listService.InviteAsync(aliceUser, shared.Id);
        await listService.JoinAsync(bobUser, new(shared.Id, invite.Token));
        var bobPrivate = (await workspaceService.GetProfileAsync(bobUser)).DefaultListId;
        var task = await taskService.CreateAsync(aliceUser, JsonSerializer.SerializeToElement(new { title = "Task", note = "Private note" }));
        var attached = await taskService.AttachAsync(aliceUser, task.ListId, task.Id, "test.txt", "text/plain", new MemoryStream([1, 2, 3]));
        var arguments = new Dictionary<string, object?> { ["listId"] = task.ListId, ["taskId"] = task.Id, ["targetListId"] = shared.Id };

        Assert.Equal("List not found.", await FailAsync(bob, "move_task", arguments));
        Assert.Equal("List not found.", await FailAsync(alice, "move_task", new(arguments) { ["targetListId"] = bobPrivate }));

        var moved = await CallAsync(alice, "move_task", arguments);

        Assert.Equal(shared.Id, moved.GetProperty("listId").GetString());
        Assert.Equal("Private note", moved.GetProperty("note").GetString());
        var visible = (await CallAsync(bob, "list_tasks", new() { ["listId"] = shared.Id })).GetProperty("tasks");
        Assert.Equal("Private note", Assert.Single(visible.EnumerateArray()).GetProperty("note").GetString());
        var (_, content) = await taskService.OpenAttachmentAsync(bobUser, shared.Id, task.Id, attached.Attachments[0].Id);
        using (content)
        {
            Assert.Equal(1, content.ReadByte());
            Assert.Equal(2, content.ReadByte());
            Assert.Equal(3, content.ReadByte());
        }
        Assert.Equal(0, (await CallAsync(alice, "list_tasks", new() { ["listId"] = task.ListId })).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Imported_tasks_keep_their_order_and_errors_are_reported_for_each()
    {
        await using var alice = await ConnectAsync("alice");

        var results = await CallAsync(alice, "create_tasks", new()
        {
            ["tasks"] = new object[]
            {
                new { title = "One", dueDate = "2027-01-31", taskType = "deadline", important = true },
                new { title = "Two", taskType = "deadline" },
                new { title = "Three", note = "From my old app" },
                new { title = "Four" },
            },
        });

        Assert.Equal([true, false, true, true], results.EnumerateArray().Select(r => r.TryGetProperty("id", out _)));
        Assert.Contains("due date", results[1].GetProperty("error").GetString());
        var tasks = (await CallAsync(alice, "list_tasks")).GetProperty("tasks");
        Assert.Equal(["One", "Three", "Four"], Titles(tasks));
        Assert.Equal("2027-01-31", tasks[0].GetProperty("dueDate").GetString());
    }

    [Fact]
    public async Task Imported_tasks_go_above_existing_tasks_with_high_order()
    {
        await using var alice = await ConnectAsync("alice");
        await CallAsync(alice, "create_tasks", new() { ["tasks"] = new[] { new { title = "Existing" } } });
        var existing = (await CallAsync(alice, "list_tasks")).GetProperty("tasks")[0];
        await app.Services.GetRequiredService<TaskService>().UpdateAsync(
            new CurrentUser("alice", "Alice", "alice@example.com"),
            existing.GetProperty("listId").GetString()!, existing.GetProperty("id").GetString()!,
            JsonSerializer.SerializeToElement(new { order = 1e20 }));
        await CallAsync(alice, "create_tasks", new()
        {
            ["tasks"] = new object[] { new { title = "First" }, new { title = "Bad", taskType = "deadline" }, new { title = "Last" } },
        });

        var tasks = (await CallAsync(alice, "list_tasks")).GetProperty("tasks");
        Assert.Equal(["First", "Last", "Existing"], Titles(tasks));
        AssertReorderable(tasks[0].GetProperty("order").GetDouble(), tasks[1].GetProperty("order").GetDouble());
        AssertReorderable(tasks[1].GetProperty("order").GetDouble(), tasks[2].GetProperty("order").GetDouble());
    }

    [Fact]
    public async Task Imported_tasks_leave_room_for_reordering()
    {
        await using var alice = await ConnectAsync("alice");
        await CallAsync(alice, "create_tasks", new()
        {
            ["tasks"] = new[] { new { title = "First" }, new { title = "Second" }, new { title = "Third" } },
        });

        var tasks = (await CallAsync(alice, "list_tasks")).GetProperty("tasks");
        AssertReorderable(tasks[0].GetProperty("order").GetDouble(), tasks[1].GetProperty("order").GetDouble());
        AssertReorderable(tasks[1].GetProperty("order").GetDouble(), tasks[2].GetProperty("order").GetDouble());
    }

    [Fact]
    public async Task Import_reports_when_no_reorderable_order_is_available()
    {
        await using var alice = await ConnectAsync("alice");
        await CallAsync(alice, "create_tasks", new() { ["tasks"] = new[] { new { title = "Existing" } } });
        var existing = (await CallAsync(alice, "list_tasks")).GetProperty("tasks")[0];
        await app.Services.GetRequiredService<TaskService>().UpdateAsync(
            new CurrentUser("alice", "Alice", "alice@example.com"),
            existing.GetProperty("listId").GetString()!, existing.GetProperty("id").GetString()!,
            JsonSerializer.SerializeToElement(new { order = double.MaxValue }));

        var result = await CallAsync(alice, "create_tasks", new() { ["tasks"] = new[] { new { title = "New" } } });

        Assert.Contains("No reorderable task order", result[0].GetProperty("error").GetString());
        Assert.Equal(1, (await CallAsync(alice, "list_tasks")).GetProperty("total").GetInt32());
    }

    private static void AssertReorderable(double above, double below)
    {
        for (var i = 0; i < 8; i++)
        {
            var midpoint = (above + below) / 2;
            Assert.True(midpoint > below && midpoint < above);
            above = midpoint;
        }
    }

    [Fact]
    public async Task Update_only_changes_the_given_fields()
    {
        await using var alice = await ConnectAsync("alice");
        await CallAsync(alice, "create_tasks", new()
        {
            ["tasks"] = new[] { new { title = "Call mum", note = "After 6 pm", dueDate = "2027-01-31" } },
        });
        var task = (await CallAsync(alice, "list_tasks")).GetProperty("tasks")[0];
        var target = new Dictionary<string, object?>
        {
            ["listId"] = task.GetProperty("listId").GetString(),
            ["taskId"] = task.GetProperty("id").GetString(),
        };

        var updated = await CallAsync(alice, "update_task", new(target)
        {
            ["changes"] = new { completed = true },
            ["clear"] = new[] { "dueDate" },
        });

        Assert.Equal("Call mum", updated.GetProperty("title").GetString());
        Assert.Equal("After 6 pm", updated.GetProperty("note").GetString());
        Assert.True(updated.GetProperty("completed").GetBoolean());
        Assert.False(updated.TryGetProperty("dueDate", out _));
        Assert.Equal(0, (await CallAsync(alice, "list_tasks")).GetProperty("total").GetInt32());
        Assert.Equal(1, (await CallAsync(alice, "list_tasks", new() { ["includeCompleted"] = true })).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Tasks_can_be_searched_and_paged()
    {
        await using var alice = await ConnectAsync("alice");
        await CallAsync(alice, "create_tasks", new()
        {
            ["tasks"] = new object[] { new { title = "Buy milk" }, new { title = "Shop", note = "MILK" }, new { title = "Sleep" } },
        });

        var page = await CallAsync(alice, "list_tasks", new() { ["search"] = "milk", ["skip"] = 1, ["limit"] = 1 });

        Assert.Equal(2, page.GetProperty("total").GetInt32());
        Assert.Equal(["Shop"], Titles(page.GetProperty("tasks")));
    }

    [Fact]
    public async Task Invalid_arguments_are_explained()
    {
        await using var alice = await ConnectAsync("alice");

        Assert.Contains("priority", await FailAsync(alice, "create_tasks", new()
        {
            ["tasks"] = new[] { new { title = "x", priority = "high" } },
        }));
        Assert.Equal("Give between 1 and 100 tasks.", await FailAsync(alice, "create_tasks", new()
        {
            ["tasks"] = Enumerable.Repeat(new { title = "x" }, 101),
        }));
        Assert.Contains("listId", await FailAsync(alice, "delete_list", []));
    }

    [Fact]
    public async Task Lists_groups_and_categories_can_be_organized()
    {
        await using var alice = await ConnectAsync("alice");
        var group = (await CallAsync(alice, "create_group", new() { ["name"] = "Home" })).GetProperty("id").GetString();
        var list = await CallAsync(alice, "create_list", new() { ["name"] = "Food", ["icon"] = "🛒", ["defaultTaskType"] = "shopping" });
        var listId = list.GetProperty("id").GetString();
        await CallAsync(alice, "arrange_sidebar", new()
        {
            ["groups"] = new[] { group },
            ["lists"] = new[] { new { listId, groupId = group } },
        });
        await CallAsync(alice, "update_list", new() { ["listId"] = listId, ["name"] = "Groceries" });
        var category = await CallAsync(alice, "create_category", new() { ["name"] = "Urgent", ["color"] = "red" });
        await CallAsync(alice, "update_category", new() { ["categoryId"] = category.GetProperty("id").GetString(), ["color"] = "blue" });

        var workspace = await CallAsync(alice, "get_workspace");

        var updated = workspace.GetProperty("lists").EnumerateArray().Single(l => l.GetProperty("id").GetString() == listId);
        Assert.Equal("Groceries", updated.GetProperty("name").GetString());
        Assert.Equal("🛒", updated.GetProperty("icon").GetString());
        Assert.Equal("shopping", updated.GetProperty("defaultTaskType").GetString());
        Assert.Equal(group, updated.GetProperty("groupId").GetString());
        Assert.Equal("Urgent", workspace.GetProperty("categories")[0].GetProperty("name").GetString());
        Assert.Equal("blue", workspace.GetProperty("categories")[0].GetProperty("color").GetString());
    }

    private static async Task<WebApplication> StartAsync(string clientId)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENTRA_CLIENT_ID"] = clientId,
            ["WEBSITE_HOSTNAME"] = "func-todo.example.net",
        });
        builder.Services.AddMvcCore();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<WorkspaceService>();
        builder.Services.AddSingleton<ListService>();
        builder.Services.AddSingleton<TaskService>();
        builder.Services.AddSingleton<IDocumentStore, InMemoryStore>();
        builder.Services.AddSingleton<IFileStore, InMemoryFiles>();
        builder.Services.AddSingleton<IAuthenticator, NameAuthenticator>();
        builder.Services.AddSingleton<Api>();
        builder.Services.AddTodoMcp();

        var app = builder.Build();
        app.Map($"/{McpEndpoint.Route}", (HttpContext context, Api api) => ExecuteAsync(context, () => api.Mcp(context.Request)));
        app.Map($"/{McpEndpoint.MetadataRoute}", (HttpContext context, Api api) =>
            ExecuteAsync(context, () => Task.FromResult(api.GetMcpMetadata(context.Request))));
        await app.StartAsync();
        return app;
    }

    private static async Task ExecuteAsync(HttpContext context, Func<Task<IActionResult>> function)
    {
        // The Functions host runs functions outside the flow of the ASP.NET Core request.
        context.RequestServices.GetRequiredService<IHttpContextAccessor>().HttpContext = null;
        var result = await function();
        await result.ExecuteResultAsync(new(context, new RouteData(), new ActionDescriptor()));
    }

    private static string Address(WebApplication app) => $"{app.Urls.Single()}/mcp";

    private static string MetadataAddress(WebApplication app) => $"{app.Urls.Single()}/.well-known/oauth-protected-resource/mcp";

    private Task<McpClient> ConnectAsync(string user) => McpClient.CreateAsync(new HttpClientTransport(new()
    {
        Endpoint = new(Address(app)),
        TransportMode = HttpTransportMode.StreamableHttp,
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = user },
    }));

    private static async Task<JsonElement> CallAsync(McpClient client, string tool, Dictionary<string, object?>? arguments = null)
    {
        var result = await client.CallToolAsync(tool, arguments);
        var text = Text(result);
        Assert.False(result.IsError is true, text);
        return text.StartsWith('{') || text.StartsWith('[') ? JsonDocument.Parse(text).RootElement : default;
    }

    private static async Task<string> FailAsync(McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments);
        Assert.True(result.IsError);
        return Text(result);
    }

    private static string Text(CallToolResult result) => Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;

    private static IEnumerable<string?> Titles(JsonElement tasks) =>
        tasks.EnumerateArray().Select(t => t.GetProperty("title").GetString());

    private sealed class NameAuthenticator : IAuthenticator
    {
        public Task<CurrentUser> AuthenticateAsync(string? authorization) => authorization switch
        {
            "alice" => Task.FromResult(new CurrentUser("alice", "Alice", "alice@example.com")),
            "bob" => Task.FromResult(new CurrentUser("bob", "Bob", "bob@example.com")),
            _ => throw ApiException.Unauthorized(),
        };
    }
}
