using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;
using TodoApi.Auth;
using TodoApi.Services;

namespace TodoApi.Mcp;

/// <summary>
/// Runs the MCP server inside an HTTP function. It keeps no session, so any instance can answer any request,
/// and each request carries the token of the user it acts for.
/// </summary>
public sealed class McpEndpoint(IServiceProvider services, IHttpContextAccessor accessor, IConfiguration config)
{
    // Under the "api" prefix of the Functions host, so clients find it through the challenge, not at the root of the site.
    public const string MetadataRoute = "mcp/.well-known/oauth-protected-resource";

    private readonly Lazy<RequestDelegate> handler = new(() => BuildHandler(services));

    // Microsoft Entra ID requires this exact address to be an identifier URI of the app registration. See identity.bicep.
    private readonly string? url =
        config["ENTRA_CLIENT_ID"] is { Length: > 0 } && config["WEBSITE_HOSTNAME"] is { Length: > 0 } host
            ? $"https://{host}/api/mcp"
            : null;

    private string Scope => $"{url}/{TokenAuthenticator.RequiredScope}";

    /// <summary>Tells clients without a valid token where to sign in (RFC 9728).</summary>
    public string Challenge => url is null
        ? "Bearer"
        : string.Join(" ", "Bearer", $"resource_metadata=\"{url}{MetadataRoute["mcp".Length..]}\", scope=\"{Scope}\"");

    /// <summary>Null while sign-in is not configured.</summary>
    public object? Metadata => url is null ? null : new
    {
        resource = url,
        authorization_servers = new[] { TokenAuthenticator.McpAuthority },
        scopes_supported = new[] { Scope },
        bearer_methods_supported = new[] { "header" },
    };

    public Task HandleAsync(HttpContext context, CurrentUser user)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            // Clients try GET to receive notifications, which need a session.
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = HttpMethods.Post;
            return Task.CompletedTask;
        }

        // The Functions host does not set the accessor, which the tools need to know who is calling.
        context.Features.Set(user);
        accessor.HttpContext = context;
        return handler.Value(context);
    }

    /// <summary>The SDK only exposes its handler as a route, and here the Functions host does the routing.</summary>
    private static RequestDelegate BuildHandler(IServiceProvider services)
    {
        var routes = new Routes(services);
        routes.MapMcp();
        return routes.DataSources.SelectMany(source => source.Endpoints).Single().RequestDelegate!;
    }

    private sealed class Routes(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider => services;
        public ICollection<EndpointDataSource> DataSources { get; } = [];
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(services);
    }
}

public static class McpRegistration
{
    internal static readonly JsonSerializerOptions JsonOptions = new(Json.Options)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    };

    public static void AddTodoMcp(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<McpEndpoint>();
        services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new() { Name = "todo", Title = "To Do", Version = "1.0.0" };
                options.ServerInstructions = TodoTools.Instructions;
            })
            .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools<TodoTools>(JsonOptions)
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, cancellation) =>
            {
                try
                {
                    return await next(request, cancellation);
                }
                catch (Exception e) when (Explain(e) is { } message)
                {
                    return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = message }] };
                }
            }));
    }

    /// <summary>What the assistant can correct. The SDK hides the details of any other failure.</summary>
    private static string? Explain(Exception e) => e is JsonException or ArgumentException { ParamName: "arguments" }
        ? $"Invalid arguments: {e.Message}"
        : ApiException.From(e)?.Message;
}
