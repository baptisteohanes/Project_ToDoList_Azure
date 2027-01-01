# Project_ToDoList_Azure

A simple web app to replace the deprecating Microsoft ToDo app, hosted in Azure.

- **Tasks**: actions, deadlines or shopping items, with due date, importance, note, files (10 MB each) and an assignee. Completed tasks move to the bottom of their list.
- **Lists**: every task is in one, "Tasks" by default. Lists can be ordered, put in groups, and shared with an invitation link.
- **My Day**: a private selection of tasks that starts afresh every day, with suggestions.
- **Categories**: yours, reusable on any task of any list.
- **GitHub Copilot**: manage your tasks, or import them from another app, by asking Copilot. See [Use with GitHub Copilot](#use-with-github-copilot).
- English and French, light and dark themes, desktop and mobile.

Each person can have up to 200 lists, 50 groups and 100 categories; each list up to 50 members; each task up to 10 files.

## Architecture

```mermaid
flowchart LR
  browser[Browser] -->|site, and /api with access token| swa[Static Web Apps<br>Standard]
  browser -->|sign in| entra[Microsoft Entra ID<br>personal and work accounts]
  swa -->|/api| api[Azure Functions<br>.NET 10, Flex Consumption]
  copilot[GitHub Copilot] -->|sign in| entra
  copilot -->|MCP, access token| api
  api -->|managed identity| cosmos[(Cosmos DB)]
  api -->|managed identity| blob[(Blob Storage<br>files)]
```

| Folder | Content |
|---|---|
| `frontend/` | The site: plain HTML, CSS and JavaScript modules, no build step |
| `api/`, `api.tests/` | The API and its tests |
| `infra/` | `main.bicep` (all Azure resources, one resource group) and `identity.bicep` (sign-in) |
| `tools/`, `frontend.tests/` | Local server, vendoring of the Fluent 2 tokens and icons, frontend tests |

Choices worth knowing:

- **The Function App is linked to the static site**, which serves it at `/api`, on the same address and without CORS. This requires the Standard plan. The functions built into Static Web Apps would be free, but they do not support managed identities, so the API would need stored secrets to reach its data. They also [replace the `Authorization` header](https://github.com/Azure/static-web-apps/issues/34), which GitHub Copilot uses to sign in.
- **Azure refuses requests sent directly to the Function App**, except to the MCP server. This does not identify users: the API checks the access token of every request. Requests through the site are limited to 45 seconds.
- **Files are in Blob Storage**, in the storage account that Azure Functions requires anyway: Cosmos DB documents are limited to 2 MB.
- **Users are identified by tenant and object id**, never by email address, which can change or be reused. This is why lists are shared with a link.
- **The MCP server is part of the API**, at `/mcp` on the address of the Function App, because the site only forwards `/api`. Its tools call the same code as the site, as the person who signed in to Copilot, so they have exactly the same rights.
- **No keys**: the API uses a managed identity, and key access is disabled on Cosmos DB and Storage.

### Costs

Static Web Apps uses the Standard plan, which has a [fixed monthly price](https://azure.microsoft.com/pricing/details/app-service/static/) for each environment. Functions and Application Insights stay free within their monthly allowances; blob storage costs a few cents per GB.
Cosmos DB is serverless, billed per request and per GB stored, because its free tier does not exist on internal Microsoft subscriptions. On another subscription, one account can use it: set the `COSMOS_FREE_TIER` variable of an environment to `true` *before* its first deployment, as it cannot be changed on an existing account.

## Use with GitHub Copilot

The API is also an [MCP](https://modelcontextprotocol.io) server. Copilot signs in with your Microsoft account, like the site, and only sees your own tasks and the lists shared with you. The address of the server ends with `/mcp`, and is shown in the summary of the deployment. Sign in to the site once before connecting Copilot.

**Visual Studio Code**: run *MCP: Add Server* from the command palette, choose *HTTP*, then enter the address. Or add it to `mcp.json`:

```json
{
  "servers": {
    "todo": { "type": "http", "url": "https://<name of the function app>.azurewebsites.net/mcp" }
  }
}
```

**GitHub Copilot CLI**: add the server to `~/.copilot/mcp-config.json`:

```json
{
  "mcpServers": {
    "todo": {
      "type": "http",
      "url": "https://<name of the function app>.azurewebsites.net/mcp",
      "oauthClientId": "<MCP client id>",
      "oauthPublicClient": true,
      "tools": ["*"]
    }
  }
}
```

The MCP client id is not a secret. This prints it, once [sign-in is turned on](#4-turn-on-sign-in):

*Bash and PowerShell*

```bash
az deployment group show --resource-group="$rg" -n identity --query properties.outputs.mcpClientId.value -o tsv
```

To import tasks, give Copilot an export of the other app, or connect the MCP server of that app too, then ask for example: *Create a list in To Do for each list of this file, and import its tasks with their notes and due dates.*

Copilot can manage tasks, lists, groups, categories and My Day. Sharing lists and handling files can only be done on the site. Moving a task to a shared list makes its notes and files accessible to that list's members.

### MCP tools

- `get_workspace` returns lists, groups, categories and My Day, without loading all tasks. Call it first to get the ids needed by other tools.
- `list_tasks` returns `total` and a page of tasks. Use `listId` to select a list, `search` to match titles or notes, and `skip` and `limit` to page through results (`limit` defaults to 100, up to 200). Completed tasks are excluded unless `includeCompleted` is true. Results follow list order, with incomplete tasks first, then descending task order and task id as a tie-breaker.
- `create_tasks` imports 1–100 tasks into one list (the default list if `listId` is omitted). Tasks keep their input order above existing tasks, with gaps for manual reordering. Each input gets an id or error: a failed task does not roll back successful ones. Check the results and use `list_tasks` before retrying to avoid duplicates. If no reorderable position remains above existing tasks, the tool reports an error rather than creating tied positions.
- `update_task` changes only supplied fields. Use `clear` to empty `note`, `quantity`, `dueDate` or `assigneeId`. `update_list` and `update_category` also preserve omitted fields.
- `move_task` takes `listId`, `taskId` and `targetListId`. You must be a member of both lists. The task keeps its note and files, which become accessible to the destination list's members.
- `delete_task` permanently deletes the task and its files. Use `update_task` to mark a task completed instead.
- List tools: `create_list`, `update_list`, `delete_list`. Group and sidebar tools: `create_group`, `rename_group`, `delete_group`, `arrange_sidebar`. Category tools: `create_category`, `update_category`, `delete_category`. My Day tools: `add_to_my_day`, `remove_from_my_day`.

MCP uses stateless HTTP at `/mcp`; the site's REST routes remain under `/api`. OAuth protected resource metadata is at `/.well-known/oauth-protected-resource/mcp`, and unauthenticated requests advertise it in `WWW-Authenticate`. The advertised resource is the exact MCP server URL, with scope `<MCP server URL>/access_as_user`.

## Deployment

GitHub Actions does the deployment, to two independent environments:

| Merging a pull request into | GitHub environment | Resource group (example) |
|---|---|---|
| `dev` | `Dev` | `rg-sbx-todolist-dev` |
| `main` | `Prod` | `rg-sbx-todolist-prod` |

Each merge runs the tests, then deploys the infrastructure, the API and the site, and checks that they answer. A direct push to these branches is not deployed. Running the *Azure IaC* workflow by hand on one of them only runs the tests and validates the infrastructure, without deploying anything.

To set up an environment, follow these steps in order. The examples are for `Dev`. For `Prod`, replace `Dev` with `Prod` and the `dev` branch with `main`, and set `rg` to a separate resource group, such as `rg-sbx-todolist-prod`. Run the commands from a clone of the repository, in Bash or PowerShell. Keep to the same one throughout, because the commands reuse variables; a block marked *Bash and PowerShell* works in both.

1. [Prepare Azure](#1-prepare-azure)
2. [Configure the GitHub environment](#2-configure-the-github-environment)
3. [Deploy](#3-deploy)
4. [Turn on sign-in](#4-turn-on-sign-in)
5. [Use a custom domain](#5-use-a-custom-domain-optional) (optional)

The name of each resource group is free to choose, but each environment needs its own group and its own pipeline identity. The commands read the name from a shell variable: set it first, and again whenever you open a new terminal or switch to the other environment.

*Bash*

```bash
rg="rg-sbx-todolist-dev"
```

*PowerShell*

```powershell
$rg = "rg-sbx-todolist-dev"
```

### Prerequisites

- The [Azure](https://learn.microsoft.com/cli/azure/install-azure-cli) and [GitHub](https://cli.github.com) CLIs, signed in with `az login` and `gh auth login`.
- An Azure subscription where you can create a resource group, register resource providers and assign roles, such as with the **Owner** role.
- For step 4, an account allowed to create app registrations in Microsoft Entra ID and to deploy to the resource group.
- The **admin** role on the GitHub repository, with its `dev` and `main` branches already created.
- A region that offers .NET 10 on the Flex Consumption plan. The output of this command must include version `10.0`:

  *Bash and PowerShell*

  ```bash
  az functionapp list-flexconsumption-runtimes --location westeurope --runtime dotnet-isolated
  ```

- No policy that disables public network access on Storage and Cosmos DB, or an exemption from it on the resource group. The API reaches them over their public endpoints, protected by its managed identity.

### 1. Prepare Azure

Choose the subscription, then register the resource providers (once per subscription). The pipeline cannot do it, because it only has access to the resource group.

*Bash*

```bash
az account set --subscription <subscription id>
for provider in Microsoft.DocumentDB Microsoft.Insights Microsoft.ManagedIdentity \
  Microsoft.OperationalInsights Microsoft.Storage Microsoft.Web; do
  az provider register --namespace "$provider" --wait
done
```

*PowerShell*

```powershell
az account set --subscription <subscription id>
foreach ($provider in "Microsoft.DocumentDB", "Microsoft.Insights", "Microsoft.ManagedIdentity",
  "Microsoft.OperationalInsights", "Microsoft.Storage", "Microsoft.Web") {
  az provider register --namespace "$provider" --wait
}
```

Create the resource group, with the name chosen above. Its region is used for every resource except the static site, which is in `westeurope`.

*Bash and PowerShell*

```bash
az group create --name="$rg" -l westeurope
```

Create a separate pipeline identity for each environment. Grant it **Contributor** and **Role Based Access Control Administrator** on its own resource group to deploy resources and grant the API access to storage. Before deploying, check the effective access of both identities and remove any access to the other environment's resource group, including access inherited from a subscription or management group or granted through group membership.

*Bash*

```bash
az identity create --resource-group="$rg" -n id-todo-pipeline
principal=$(az identity show --resource-group="$rg" -n id-todo-pipeline --query principalId -o tsv)
scope=$(az group show --name="$rg" --query id -o tsv)
for role in "Contributor" "Role Based Access Control Administrator"; do
  az role assignment create --role "$role" --scope "$scope" \
    --assignee-object-id "$principal" --assignee-principal-type ServicePrincipal
done
```

*PowerShell*

```powershell
az identity create --resource-group="$rg" -n id-todo-pipeline
$principal = az identity show --resource-group="$rg" -n id-todo-pipeline --query principalId -o tsv
$scope = az group show --name="$rg" --query id -o tsv
foreach ($role in "Contributor", "Role Based Access Control Administrator") {
  az role assignment create --role "$role" --scope "$scope" `
    --assignee-object-id "$principal" --assignee-principal-type ServicePrincipal
}
```

Let the GitHub environment sign in as this identity, without any password:

*Bash*

```bash
subject=$(gh api "repos/{owner}/{repo}" \
  --jq '"repo:\(.owner.login)@\(.owner.id)/\(.name)@\(.id):environment:Dev"')
az identity federated-credential create --resource-group="$rg" --identity-name id-todo-pipeline -n github \
  --issuer https://token.actions.githubusercontent.com --audiences api://AzureADTokenExchange --subject "$subject"
```

*PowerShell*

```powershell
$repo = gh api "repos/{owner}/{repo}" | ConvertFrom-Json
$subject = "repo:$($repo.owner.login)@$($repo.owner.id)/$($repo.name)@$($repo.id):environment:Dev"
az identity federated-credential create --resource-group="$rg" --identity-name id-todo-pipeline -n github `
  --issuer https://token.actions.githubusercontent.com --audiences api://AzureADTokenExchange --subject "$subject"
```

The subject must match exactly what GitHub sends, including the case of the environment name. Repositories created before July 15, 2026 may still use the format without ids, `repo:<owner>/<repository>:environment:Dev`. The `azure/login` step of the workflow prints the actual value as `subject claim`.

### 2. Configure the GitHub environment

Create the environment, then set its variables:

*Bash*

```bash
gh api -X PUT "repos/{owner}/{repo}/environments/Dev"
gh variable set AZURE_CLIENT_ID --env Dev \
  --body "$(az identity show --resource-group="$rg" -n id-todo-pipeline --query clientId -o tsv)"
gh variable set AZURE_TENANT_ID --env Dev --body "$(az account show --query tenantId -o tsv)"
gh variable set AZURE_SUBSCRIPTION_ID --env Dev --body "$(az account show --query id -o tsv)"
gh variable set AZURE_RESOURCE_GROUP --env Dev --body "$rg"
gh variable set APP_ENVIRONMENT --env Dev --body Dev
```

*PowerShell*

```powershell
gh api -X PUT "repos/{owner}/{repo}/environments/Dev"
gh variable set AZURE_CLIENT_ID --env Dev `
  --body "$(az identity show --resource-group="$rg" -n id-todo-pipeline --query clientId -o tsv)"
gh variable set AZURE_TENANT_ID --env Dev --body "$(az account show --query tenantId -o tsv)"
gh variable set AZURE_SUBSCRIPTION_ID --env Dev --body "$(az account show --query id -o tsv)"
gh variable set AZURE_RESOURCE_GROUP --env Dev --body "$rg"
gh variable set APP_ENVIRONMENT --env Dev --body Dev
```

| Variable | Required | Value |
|---|---|---|
| `AZURE_CLIENT_ID` | Yes | Client id of the pipeline identity |
| `AZURE_TENANT_ID` | Yes | Tenant of the subscription |
| `AZURE_SUBSCRIPTION_ID` | Yes | Subscription of the resource group |
| `AZURE_RESOURCE_GROUP` | Yes | Name of the resource group, such as `rg-sbx-todolist-dev`. The pipeline deploys to the group named here, so check that it is not the one of the other environment. Set it only in the environments: the pipeline stops if it is also set for the repository or organization |
| `APP_ENVIRONMENT` | For sign-in | Environment suffix, such as `Dev` or `Prod`; produces "To Do (Dev)" or "To Do (Prod)" in the app title and on the sign-in page |
| `ENTRA_CLIENT_ID` | For sign-in | Client id of the app registration, created in [step 4](#4-turn-on-sign-in) |
| `COSMOS_FREE_TIER` | No | `true` to use the free tier of Cosmos DB, `false` by default. Set it *before* the first deployment, see [Costs](#costs) |
| `CUSTOM_DOMAIN` | No | Domain of the site, see [step 5](#5-use-a-custom-domain-optional) |

These are variables, not secrets: the pipeline needs no secret. A change applies from the next deployment.

Changing `AZURE_RESOURCE_GROUP` on an environment that is already deployed creates a new, empty app in the other group, at a new address. The existing app and its data stay in the previous group. The same applies to `AZURE_SUBSCRIPTION_ID` and `AZURE_TENANT_ID`, for example to move to another tenant. Before following all the steps again for the new group, delete the variables that only suit the previous site, ignoring the error if one is not set:

*Bash and PowerShell*

```bash
gh variable delete ENTRA_CLIENT_ID --env Dev
gh variable delete CUSTOM_DOMAIN --env Dev
```

Otherwise the app keeps using the previous app registration, which does not accept the new address, and the deployment fails until the CNAME record of the custom domain points to the new site.

It is recommended to restrict each environment to its branch, in *Settings > Environments > Deployment branches and tags*, so that a workflow on another branch cannot use its identity.

### 3. Deploy

Optionally, check the configuration without deploying anything:

*Bash and PowerShell*

```bash
gh workflow run azure-iac.yml --ref dev
```

Then merge a pull request into `dev`. The summary of the workflow run shows the address of the site.

To deploy again without a new pull request, such as after changing a variable, rerun the last deployment. This lists the runs with their ids:

*Bash and PowerShell*

```bash
gh run list --workflow azure-iac.yml --branch dev --event push
gh run rerun <id of the last deployment run>
```

### 4. Turn on sign-in

Until this is done, the site is online but nobody can sign in. The environment must be deployed first, because the address of its site is part of the app registration.

*Bash*

```bash
az deployment group create --resource-group="$rg" -f infra/identity.bicep \
  --parameters appEnvironment="$(gh variable get APP_ENVIRONMENT --env Dev)" \
    customDomain="$(gh variable get CUSTOM_DOMAIN --env Dev)" \
  --query properties.outputs.clientId.value -o tsv
gh variable set ENTRA_CLIENT_ID --env Dev --body <client id printed above>
gh run rerun <id of the last deployment run>
```

*PowerShell*

```powershell
az deployment group create --resource-group="$rg" -f infra/identity.bicep `
  --parameters appEnvironment="$(gh variable get APP_ENVIRONMENT --env Dev)" `
    customDomain="$(gh variable get CUSTOM_DOMAIN --env Dev)" `
  --query properties.outputs.clientId.value -o tsv
gh variable set ENTRA_CLIENT_ID --env Dev --body <client id printed above>
gh run rerun <id of the last deployment run>
```

The command also lets [GitHub Copilot](#use-with-github-copilot) sign in. It adds the exact `/mcp` URL as an identifier URI, preauthorizes Visual Studio Code, and creates a second, public-client app registration for Copilot CLI. If the environment was deployed before this feature existed, rerun the `az deployment` command for each existing environment.

Deploy the updated infrastructure through the pipeline too: `infra/main.bicep` adds the Cosmos DB composite index required for stable task pagination. The deployment summary shows the MCP address, and the post-deployment check verifies the resource advertised by its OAuth metadata.

Sign-in from Copilot against real Entra has not yet been validated. MCP access is registered last so that a tenant refusing the MCP identifier URI should not prevent site sign-in; `mcp=false` skips the MCP registrations.

The app registration is named after `APP_ENVIRONMENT` too. To rename an existing registration, run the `az deployment` command again: it updates the registration in place, and the client id stays the same.

`gh` reports that `CUSTOM_DOMAIN` was not found when the environment has no custom domain: this is expected, and the command continues without it.

### 5. Use a custom domain (optional)

The site can also be reached at a subdomain that you own, such as `todo.example.com`, whichever DNS provider hosts it. Azure issues and renews its certificate at no cost. Root domains such as `example.com` are not supported, because they cannot have the CNAME record that proves the ownership.

1. Deploy the environment first, then get the default address of its site:

   *Bash and PowerShell*

   ```bash
   az staticwebapp list --resource-group="$rg" --query "[].defaultHostname" -o tsv
   ```

2. At your DNS provider, create a CNAME record from the subdomain to that address, without any proxy. Check that it is visible with `nslookup -type=CNAME todo.example.com`: the deployment fails until it is.
3. Let the pipeline identity follow the progress of the operation that adds the domain. Azure reports it at the level of the subscription, where the roles of [step 1](#1-prepare-azure) do not apply. Create the following role if it does not already exist in the tenant; both environments can reuse it when they share a subscription. If the role already exists, skip creation. When using another subscription in the same tenant, first add that subscription to the existing role's `AssignableScopes` with `az role definition update`, preserving its other scopes: role names must be unique within the tenant.

   *Bash*

   ```bash
   subscription="/subscriptions/$(az account show --query id -o tsv)"
   az role definition create --role-definition '{
     "Name": "Web Operation Status Reader",
     "Description": "Reads the progress of Microsoft.Web operations.",
     "Actions": ["Microsoft.Web/locations/*/read"],
     "AssignableScopes": ["'"$subscription"'"]
   }'
   ```

   *PowerShell*

   ```powershell
   $subscription = "/subscriptions/$(az account show --query id -o tsv)"
   @{
     Name = "Web Operation Status Reader"
     Description = "Reads the progress of Microsoft.Web operations."
     Actions = @("Microsoft.Web/locations/*/read")
     AssignableScopes = @($subscription)
   } | ConvertTo-Json | Set-Content role.json
   az role definition create --role-definition "@role.json"
   Remove-Item role.json
   ```

   Then assign it to the identity of each environment that has a custom domain. It is read-only, and gives no access to the resource group of the other environment. If the role is not found, wait a minute and try again:

   *Bash*

   ```bash
   subscription="/subscriptions/$(az account show --query id -o tsv)"
   principal=$(az identity show --resource-group="$rg" -n id-todo-pipeline --query principalId -o tsv)
   az role assignment create --role "Web Operation Status Reader" --scope "$subscription" \
     --assignee-object-id "$principal" --assignee-principal-type ServicePrincipal
   ```

   *PowerShell*

   ```powershell
   $subscription = "/subscriptions/$(az account show --query id -o tsv)"
   $principal = az identity show --resource-group="$rg" -n id-todo-pipeline --query principalId -o tsv
   az role assignment create --role "Web Operation Status Reader" --scope "$subscription" `
     --assignee-object-id "$principal" --assignee-principal-type ServicePrincipal
   ```

   Wait about 5 minutes before deploying, for the role to take effect.
4. Store the domain, without `https://`, in the `CUSTOM_DOMAIN` variable of the GitHub environment, then deploy again:

   *Bash and PowerShell*

   ```bash
   gh variable set CUSTOM_DOMAIN --env Dev --body todo.example.com
   gh run rerun <id of the last deployment run>
   ```

5. Run the `az deployment` command of [Turn on sign-in](#4-turn-on-sign-in) again, so that people can sign in from the new address.

The default address keeps working. After changing or deleting the variable, repeat steps 4 and 5 to update the site and the app registration. The previous domain stays attached to the site until you remove it with `az staticwebapp hostname delete`.

### Settings of the deployed app

The deployment sets these, so there is nothing to configure by hand: a value changed in the Azure portal is overwritten by the next deployment.

| Setting of the Function App | Content |
|---|---|
| `AZURE_CLIENT_ID` | Client id of the managed identity of the API, not of the pipeline identity that has the same variable name in GitHub |
| `COSMOS_ENDPOINT`, `COSMOS_DATABASE` | Cosmos DB account and database |
| `STORAGE_BLOB_ENDPOINT` | Storage account of the files |
| `ENTRA_CLIENT_ID` | App registration whose tokens are accepted. When empty, the API answers 503 to every request |
| `AzureWebJobsStorage__*` | Storage of the Functions host, accessed with the managed identity |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Destination of the logs |

The deployment also links the Function App to the site and sets its App Service authentication, which refuses direct requests: leave it on.

The site reads `config.json`, generated by the pipeline with the path of the API, `ENTRA_CLIENT_ID` and `APP_ENVIRONMENT`.

### Troubleshooting

| Message | Solution |
|---|---|
| `No matching federated identity record found` | The subject of the federated credential differs from the `subject claim` printed by the `azure/login` step: correct it as in [step 1](#1-prepare-azure) |
| `AZURE_RESOURCE_GROUP is not set` | Set this variable in the GitHub environment, as in [step 2](#2-configure-the-github-environment) |
| `AZURE_RESOURCE_GROUP must only be set in the GitHub environments` | Delete this variable from the repository, or stop sharing the organization variable with it, then set it in each environment, as in [step 2](#2-configure-the-github-environment) |
| `ResourceGroupNotFound`, or `AuthorizationFailed` on `resourceGroups/read` | Check that `AZURE_RESOURCE_GROUP` is the exact name of an existing resource group, and that the pipeline identity has its roles on it, as in [step 1](#1-prepare-azure) |
| `Could not verify a merged PR` or `Expected a non-forced update` | Deploy by merging a pull request, not by pushing to or creating the branch |
| `MissingSubscriptionRegistration` | Register the resource provider that it names, as in [step 1](#1-prepare-azure) |
| `AuthorizationFailed` on `roleAssignments/write` | Give the pipeline identity the Role Based Access Control Administrator role |
| `AuthorizationFailed` on `staticSitesOperationStatuses/read`, shown on the deployment in the Azure portal while the *Deploy Bicep* step keeps running | Give the pipeline identity the role of [step 5](#5-use-a-custom-domain-optional), even without a custom domain. Cancel the deployment in Azure and the workflow run if they are still running, then rerun it |
| `Public network access is Disabled` | Ask for a policy exemption on the resource group, then deploy again |
| The Function App answers 401 to a direct request to `/api`, even with a valid token | This is expected: use the address of the site, followed by `/api` |
| `Expected '401 api' through the site` | The message gives the three replies, where `api` means that the API itself answered. In the Azure portal, check that the Function App is linked in the *APIs* page of the static web app. If only MCP fails, check the excluded paths in the authentication settings of the Function App. Then deploy again |
| `ENTRA_CLIENT_ID is not set` | Follow [step 4](#4-turn-on-sign-in) |
| The sign-in page reports a redirect URI mismatch | Run the `az deployment` command of [step 4](#4-turn-on-sign-in) again, so that the registration has the current addresses |
| The `az deployment` command of [step 4](#4-turn-on-sign-in) fails on `app-registration-mcp-access` | The tenant does not accept the address of the MCP server as an identifier URI. People can still sign in to the site. Ask an administrator for an exemption, or add `mcp=false` after `--parameters` to finish without GitHub Copilot |
| GitHub Copilot reports `AADSTS9010010`, `AADSTS500011` or `AADSTS65002` when signing in | Run the `az deployment` command of [step 4](#4-turn-on-sign-in) again, so that the registration has the address of the MCP server |

## Local development

Requires the .NET 10 SDK, Node.js 22 or later, and Docker.

*Bash and PowerShell*

```bash
dotnet build api
docker compose up -d        # Functions host, Cosmos DB and Storage emulators
npm start --prefix tools    # http://localhost:4280
```

Locally, any name signs you in; use two browsers to try sharing. That shortcut only exists in Debug builds.

No configuration is needed: `docker-compose.yml` contains the settings of the API, including `LOCAL_COSMOS_CONNECTION`, which turns on the local mode. The local server accepts two optional environment variables, `PORT` (4280 by default) and `API_PORT` (7071 by default, the port published by Docker).

To try the MCP server in Visual Studio Code, use the address `http://localhost:7071/mcp` and add `"headers": { "Authorization": "Dev <name>" }` to the server in `mcp.json`.

To run the tests:

*Bash and PowerShell*

```bash
dotnet test api.tests
npm test --prefix tools
```

After using a new design token or icon, run `npm install`, then `npm run vendor`, in `tools/`.

## Third-party files

`frontend/vendor/` and `frontend/css/tokens.css` come from [MSAL.js](https://github.com/AzureAD/microsoft-authentication-library-for-js), [Fluent UI](https://github.com/microsoft/fluentui) and [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons), all © Microsoft Corporation under the MIT license.
