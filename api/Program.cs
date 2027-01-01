using Azure.Core;
using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Azure.Cosmos;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using TodoApi.Auth;
using TodoApi.Data;
using TodoApi.Mcp;
using TodoApi.Services;

var builder = FunctionsApplication.CreateBuilder(args);
builder.ConfigureFunctionsWebApplication();

var config = builder.Configuration;
var databaseName = config["COSMOS_DATABASE"] ?? "todo";
const string filesContainer = "attachments";

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<WorkspaceService>();
builder.Services.AddSingleton<ListService>();
builder.Services.AddSingleton<TaskService>();
builder.Services.AddSingleton<IDocumentStore, CosmosDocumentStore>();
builder.Services.AddSingleton<IFileStore, BlobFileStore>();
builder.Services.AddTodoMcp();

var cosmosOptions = new CosmosClientOptions
{
    ApplicationName = "todo-api",
    UseSystemTextJsonSerializerWithOptions = Json.Options,
    ConnectionMode = ConnectionMode.Gateway,
};

#if DEBUG
var local = config["LOCAL_COSMOS_CONNECTION"] is not null;
if (local)
{
    builder.Services.AddSingleton<IAuthenticator, DevelopmentAuthenticator>();
    builder.Services.AddSingleton(_ => new CosmosClient(config["LOCAL_COSMOS_CONNECTION"], cosmosOptions));
    builder.Services.AddSingleton(_ => new BlobContainerClient(config["AzureWebJobsStorage"], filesContainer));
}
#else
const bool local = false;
#endif

if (!local)
{
    TokenCredential credential = new ManagedIdentityCredential(
        ManagedIdentityId.FromUserAssignedClientId(Require("AZURE_CLIENT_ID")));
    builder.Services.AddSingleton(_ => new CosmosClient(Require("COSMOS_ENDPOINT"), credential, cosmosOptions));
    builder.Services.AddSingleton(_ => new BlobContainerClient(
        new Uri($"{Require("STORAGE_BLOB_ENDPOINT").TrimEnd('/')}/{filesContainer}"), credential));
    builder.Services.AddSingleton<IAuthenticator>(services => new TokenAuthenticator(
        config["ENTRA_CLIENT_ID"],
        new ConfigurationManager<OpenIdConnectConfiguration>(
            $"{TokenAuthenticator.Authority}/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever()),
        services.GetRequiredService<ILogger<TokenAuthenticator>>()));
}

builder.Services.AddSingleton(services => services.GetRequiredService<CosmosClient>().GetDatabase(databaseName));

var app = builder.Build();

#if DEBUG
if (local)
{
    // In Azure these are created by the Bicep templates.
    Database database = await app.Services.GetRequiredService<CosmosClient>().CreateDatabaseIfNotExistsAsync(databaseName);
    await database.CreateContainerIfNotExistsAsync(new ContainerProperties("users", "/pk") { DefaultTimeToLive = -1 });
    var lists = await database.CreateContainerIfNotExistsAsync(new ContainerProperties("lists", "/pk"));
    var properties = (await lists.Container.ReadContainerAsync()).Resource;
    if (!properties.IndexingPolicy.CompositeIndexes.Any(index => index.Count == 2
        && index[0].Path == "/order" && index[0].Order == CompositePathSortOrder.Descending
        && index[1].Path == "/id" && index[1].Order == CompositePathSortOrder.Ascending))
    {
        properties.IndexingPolicy.CompositeIndexes.Add(new System.Collections.ObjectModel.Collection<CompositePath>
        {
            new() { Path = "/order", Order = CompositePathSortOrder.Descending },
            new() { Path = "/id", Order = CompositePathSortOrder.Ascending },
        });
        await lists.Container.ReplaceContainerAsync(properties);
    }
    await app.Services.GetRequiredService<BlobContainerClient>().CreateIfNotExistsAsync();
}
#endif

app.Run();

string Require(string name) =>
    config[name] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Missing setting {name}.");
