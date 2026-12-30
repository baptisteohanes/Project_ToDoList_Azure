# Project_ToDoList_Azure

A simple web app to replace the deprecating Microsoft ToDo app, hosted in Azure.

- **Tasks**: actions, deadlines or shopping items, with due date, importance, note, files (10 MB each) and an assignee. Completed tasks move to the bottom of their list.
- **Lists**: every task is in one, "Tasks" by default. Lists can be ordered, put in groups, and shared with an invitation link.
- **My Day**: a private selection of tasks that starts afresh every day, with suggestions.
- **Categories**: yours, reusable on any task of any list.
- English and French, light and dark themes, desktop and mobile.

## Architecture

```mermaid
flowchart LR
  browser[Browser] -->|HTML, CSS, JS| swa[Static Web Apps<br>Free]
  browser -->|sign in| entra[Microsoft Entra ID<br>personal and work accounts]
  browser -->|access token| api[Azure Functions<br>.NET 11, Flex Consumption]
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

- **The Function App is separate from the static site.** The functions built into Static Web Apps do not support .NET 11, and linking an external app requires the paid plan. The site therefore calls the API directly, with CORS limited to its own addresses.
- **Files are in Blob Storage**, in the storage account that Azure Functions requires anyway: Cosmos DB documents are limited to 2 MB.
- **Users are identified by tenant and object id**, never by email address, which can change or be reused. This is why lists are shared with a link.
- **No keys**: the API uses a managed identity, and key access is disabled on Cosmos DB and Storage.

### Costs

Static Web Apps is free. Functions and Application Insights stay free within their monthly allowances; blob storage costs a few cents per GB.
Cosmos DB is serverless, billed per request and per GB stored, because its free tier does not exist on internal Microsoft subscriptions. On another subscription, one account can use it: set the `COSMOS_FREE_TIER` variable of an environment to `true` *before* its first deployment, as it cannot be changed on an existing account.

## Deployment

Merging a pull request into `dev` or `main` tests, then deploys the infrastructure, API and site to the `Dev` or `Prod` environment.

### Required permissions

The identity used by the pipeline (`AZURE_CLIENT_ID`) needs, on the resource group, **Contributor** and **Role Based Access Control Administrator** (to give the API access to its storage).

The API reaches Storage and Cosmos DB over their public endpoints, protected by its managed identity. A policy that disables public network access needs an exemption on the resource group.

### Naming the environment (once per environment)

The title of the app shows the environment it is deployed to, such as "To Do (Dev)". The name comes from the `APP_ENVIRONMENT` variable of each GitHub environment, and applies from the next deployment:

```bash
gh variable set APP_ENVIRONMENT --env Dev --body Dev
gh variable set APP_ENVIRONMENT --env Prod --body Prod
```

### Turning on sign-in (once per environment)

Until this is done, the site is online but nobody can sign in. It needs an account allowed to create app registrations, and the [Azure](https://learn.microsoft.com/cli/azure/install-azure-cli) and [GitHub](https://cli.github.com) CLIs. Deploy the environment first: the address of its site is part of the registration.

```bash
az login
az deployment group create -g rg-sbx-todolist-dev -f infra/identity.bicep \
  --parameters appEnvironment="$(gh variable get APP_ENVIRONMENT --env Dev)" \
    customDomain="$(gh variable get CUSTOM_DOMAIN --env Dev)" \
  --query properties.outputs.clientId.value -o tsv
gh variable set ENTRA_CLIENT_ID --env Dev --body <client id printed above>
gh run rerun <id of the last deployment run>
```

The app registration is named after the environment too, such as "To Do (Dev)", so set `APP_ENVIRONMENT` first. To rename an existing registration, run the `az deployment` command again: it updates the registration in place, and the client id stays the same.

`gh` reports that `CUSTOM_DOMAIN` was not found when the environment has no custom domain: this is expected, and the command continues without it.

### Using a custom domain (optional, once per environment)

The site can also be reached at a subdomain that you own, such as `todo.example.com`, whichever DNS provider hosts it. Azure issues and renews its certificate at no cost. Root domains such as `example.com` are not supported, because they cannot have the CNAME record that proves the ownership.

1. Deploy the environment first, then get the default address of its site:

   ```bash
   az staticwebapp list -g rg-sbx-todolist-dev --query "[].defaultHostname" -o tsv
   ```

2. At your DNS provider, create a CNAME record from the subdomain to that address, without any proxy. Check that it is visible with `nslookup -type=CNAME todo.example.com`: the deployment fails until it is.
3. Store the domain, without `https://`, in the `CUSTOM_DOMAIN` variable of the GitHub environment, then deploy again:

   ```bash
   gh variable set CUSTOM_DOMAIN --env Dev --body todo.example.com
   gh run rerun <id of the last deployment run>
   ```

4. Run the `az deployment` command of [the previous section](#turning-on-sign-in-once-per-environment) again, so that people can sign in from the new address.

The default address keeps working. After changing or deleting the variable, repeat steps 3 and 4 to update the API and the app registration. The previous domain stays attached to the site until you remove it with `az staticwebapp hostname delete`.

## Local development

Requires the .NET 11 SDK, Node.js 22 or later, and Docker.

```bash
dotnet build api
docker compose up -d        # Functions host, Cosmos DB and Storage emulators
npm start --prefix tools    # http://localhost:4280
```

Locally, any name signs you in; use two browsers to try sharing. That shortcut only exists in Debug builds.

```bash
dotnet test api.tests
npm test --prefix tools
```

After using a new design token or icon, run `npm install && npm run vendor` in `tools/`.

## Third-party files

`frontend/vendor/` and `frontend/css/tokens.css` come from [MSAL.js](https://github.com/AzureAD/microsoft-authentication-library-for-js), [Fluent UI](https://github.com/microsoft/fluentui) and [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons), all © Microsoft Corporation under the MIT license.
