# eShop.Mcp

A custom MCP (Model Context Protocol) server for eShop. It lets an AI agent, for example Claude Code, answer questions about the catalog and the orders. It can also cancel an order, but only after a human says yes.

- Design: [docs/superpowers/specs/2026-11-13-eshop-mcp-server-design.md](../../docs/superpowers/specs/2026-11-13-eshop-mcp-server-design.md)
- Decision record: [ADR-007](../../docs/adr/0007-custom-mcp-server.md)
- Demo script: [docs/demo/mcp-cancel-order.md](../../docs/demo/mcp-cancel-order.md)

## What it is and why

A generic Postgres MCP server gives the agent one tool: "run SQL". The agent must guess the table names, the status rules and the joins. It can also write, if the database user can write.

This server knows the eShop domain:

- **Task tools.** One tool for one job, for example `find_stuck_orders`. The business rules are inside the tool (what "stuck" means, whether an order can still be cancelled).
- **Resources and prompts.** The order status lifecycle and the architecture docs are MCP resources. Two prompts give a ready workflow.
- **Actions go through eShop.** `cancel_order` calls Ordering.API. The domain rules and the integration events run as for a real user. The server never writes to the database.
- **Human in the loop.** The agent cannot cancel an order alone. The user must confirm in a dialog.

The server is for one developer on a local machine. It requires an access token from Identity.API (see [Authorization](#authorization)).

## How to run

### Secrets (set up for every AppHost mode)

The AppHost has two parameters in every mode, also when you do not use the MCP server. Both have a generated default (32 characters) that Aspire keeps in the AppHost user secrets, so a fresh clone starts without any setup. To choose the values yourself, set them once:

```powershell
dotnet user-secrets set "Parameters:mcp-readonly-password" "<choose a password>" --project src/eShop.AppHost
dotnet user-secrets set "Parameters:mcp-client-secret" "<choose a secret>" --project src/eShop.AppHost
```

- `mcp-readonly-password` is the password of the Postgres role `mcp_readonly`.
- To read the generated values, run `dotnet user-secrets list --project src/eShop.AppHost` after the first start. `eval/mcp/setup-db.ps1` needs the same `mcp-readonly-password`, so either read it from there or set it with the command above before the first start.
- `mcp-client-secret` is the secret of the Identity.API client `eshop-mcp`. The server uses it to exchange the caller's token for a token for Ordering.API.

### Normal mode

Starts the full eShop app and the MCP server:

```powershell
dotnet run --project src/eShop.AppHost
```

The `mcp_readonly` role must exist in `catalogdb` and `orderingdb` (see the next section). If it does not, the server stops at startup.

### Eval mode

Starts only what the MCP server needs: Postgres, Identity.API, Catalog.API, Ordering.API and eShop.Mcp. It does not start `order-processor` and `payment-processor`, because they would move the seeded orders.

```powershell
dotnet run --project src/eShop.AppHost -- --McpEval=true
pwsh eval/mcp/setup-db.ps1 -Password <the mcp-readonly-password>
```

`eval/mcp/setup-db.ps1` creates the read-only role and loads fixed seed data (orders 9001-9020, four of them stuck for more than 2 hours). It is safe to run again. More details: [eval/mcp/README.md](../../eval/mcp/README.md).

"Stuck" means: an order in Submitted, AwaitingValidation or StockConfirmed that waits longer than the threshold. A Paid order is not stuck, because it waits for a person to ship it.

### Connect Claude Code

The server requires a token, and Identity.API has no Dynamic Client Registration. So Claude Code uses a client that is registered in advance: `claude-code`, a public client with the authorization code flow and PKCE. The AppHost registers it in run mode only. The repo file `.mcp.json` has the entry `eshop` (HTTP, `http://localhost:5230/mcp`) with the matching `oauth` block: client id, callback port `8765` and scope `eshop-mcp`.

1. Trust the .NET development certificate once, because Identity.API runs on `https://localhost:5243`:

   ```powershell
   dotnet dev-certs https --trust
   ```

2. Start the AppHost.
3. In Claude Code, run `/mcp`, select `eshop`, then **Authenticate**. Or run it from a terminal in the repo root:

   ```powershell
   claude mcp login eshop
   ```

4. Sign in on the Identity page in the browser. A consent screen then names **Claude Code** and what it asks for: choose **Yes, Allow**. Identity does not remember the answer, so it asks at every sign-in.

| User | Password | Tools |
| ------ | ---------- | ------- |
| `support` | `Pass123$` | all tools |
| `alice` | `Pass123$` | `search_catalog` only |

Identity.API seeds the `support` user only when it runs in the Development environment, as it does under the AppHost. The resources need a token, but no role. The two prompts name support-only tools, so only `support` can list and get them.

The access token lives 10 minutes, and Claude Code renews it with a refresh token for at most 8 hours; after that you sign in again. Identity.API keeps refresh tokens in memory, so after a restart of the AppHost you may have to sign in again. To change the user, clear the authentication in `/mcp` and sign out on `https://localhost:5243`, otherwise the browser session signs in the same user.

If Claude Code still rejects the certificate (Node.js does not always read the system certificate store), export the public certificate and set `NODE_EXTRA_CA_CERTS` in your own environment before you start Claude Code:

```powershell
dotnet dev-certs https --export-path "$HOME\aspnet-dev-cert.pem" --format Pem
$env:NODE_EXTRA_CA_CERTS = "$HOME\aspnet-dev-cert.pem"
claude
```

`cancel_order` is not allowed automatically in `.claude/settings.json`. Claude Code asks you before it calls the tool, and the server asks you again with the confirmation dialog.

## Authorization

- **Token.** `/mcp` accepts only a JWT from Identity.API whose audience is the canonical URL of this server (`http://localhost:5230/mcp`). A request without one gets 401 with a link to the metadata at `/.well-known/oauth-protected-resource/mcp`, which names Identity.API as the authorization server.
- **Role.** Every tool except `search_catalog` requires the role `support`.
- **Two kinds of callers.** Claude Code signs the user in with the `claude-code` client. The eShop Assistant exchanges its user's token for a token for this server (RFC 8693 token exchange, client `eshop-assistant`, scope `eshop-mcp`).
- **Resource parameter (RFC 8707).** MCP clients send the server URL as `resource`. Identity.API has an API resource named by that URL, with the scope `eshop-mcp`, so the token is bound to this server. The AppHost gives the same URL to Identity.API (`McpResourceUrl`), to the server (`Mcp:ResourceUrl`), which uses it as the accepted audience and as `resource` in its metadata, and to the eShop Assistant host (`Mcp:ResourceUrl`), which sends it as `resource` in its token exchange. Without the URL, Identity.API does not register the resource or the scope, and the server does not start. Both refuse to start with a value that is not an absolute `http` or `https` URL. If you change the URL, change `.mcp.json` too.
- **Duende license.** Duende IdentityServer counts resource indicators ("resource isolation") as an Enterprise Edition feature. Without a license key it works for development and testing and writes a license message to the log. Its trial-mode message also warns that a future version may require a restart or a license key after a request threshold. Production use needs that license.

## Tools, resources and prompts

Every tool has a title and is marked closed-world (`OpenWorld = false`). The read tools are also idempotent and return `structuredContent` with an output schema, next to the same JSON as text (the eShop Assistant gives its model one copy). The `name` argument of the architecture template can be completed.

| Kind | Name | Hints | What it does |
| ------ | ------ | ------- | -------------- |
| Tool | `search_catalog` | ReadOnly | Search products by text, brand, type, max price, stock. Descriptions come back as `untrusted_text`. |
| Tool | `get_order` | ReadOnly | One order with lines, total, "can it be cancelled?" and the next step. |
| Tool | `find_orders` | ReadOnly | Find orders by status, buyer name or minimum age. |
| Tool | `find_stuck_orders` | ReadOnly | Orders stuck in the saga for longer than a threshold, with the step they wait for. |
| Tool | `get_buyer_summary` | ReadOnly | Number of orders, total spent and last order date for one buyer. |
| Tool | `cancel_order` | Destructive | Cancel an order through Ordering.API, after the human confirms. |
| Resource | `eshop://ordering/status-lifecycle` | | The order status lifecycle and which service moves each step. |
| Resource | `eshop://docs/architecture/{+name}` | | The architecture docs of the repo. |
| Prompt | `investigate-stuck-order` | | Steps to find out why one order does not move forward. Role `support`. |
| Prompt | `daily-ordering-report` | | Steps to write a daily report with counts and stuck orders. Role `support`. |

List tools return at most 50 rows (default 20) and say when the result was cut.

## Security layers

Reads:

- **1. Read-only database role.** The server connects as `mcp_readonly`. At startup a guard checks the role: it is not a superuser, it has no INSERT, UPDATE, DELETE or TRUNCATE on any table, and it is not a member of `pg_write_all_data`. If a check fails, the server does not start.
- **2. Safe queries.** Each query runs in a read-only transaction with a 5 second statement timeout and a row limit. The result says when it was cut. All values are SQL parameters.
- **3. Untrusted text.** Free text from the database (product descriptions) is returned in a field named `untrusted_text`. The tool description tells the model not to follow instructions inside it. Buyer names and order line product names keep their field names (`buyerName`, `lines[].productName`); the descriptions of the order tools mark them as untrusted text. This labels the data; it is not a control.

Action:

- **4. Cancel only through the API.** `cancel_order` never touches the database. It exchanges the caller's token for an Ordering.API token (RFC 8693 token exchange, client `eshop-mcp`, scope `orders`) and calls Ordering.API with it. The domain rules run as normal.
- **5. Elicitation.** Before the call, the server asks the human to confirm. The dialog shows the order id, buyer, items, total, status and the reason. The same request carries the facts for a host that answers on behalf of the user, in `_meta`: `"io.github.afalinski.eshop/cancel": { "tool": "cancel_order", "orderId": 9002, "status": "AwaitingValidation" }`. Such a host reads these fields, never the text of the message. The server asks only a client that declares form elicitation; otherwise nothing is cancelled.
- **6. Signed state.** The question carries a `requestState`. It is encrypted and signed, valid for 5 minutes, usable once, and bound to the order id, the reason and the caller who was asked (`sub` and `client_id`). An answer without a matching state is refused, with no database read and no API call.
- **7. Re-check.** After the yes, the server loads the order again. If the order can no longer be cancelled (for example it is now Paid), nothing is sent. If it can, but its status differs from the one in the question, the yes is not applied and the server asks again with the new status. A client that declines this second question gets "Not cancelled: the order status changed from X to Y and the new question was not confirmed."
- **8. Client permission prompt.** `cancel_order` is not in the allow list of `.claude/settings.json`, so the client asks first.

## Threat model

The model cannot set `inputResponses`. The MCP client sets them, after it has shown the question to the human. The signed state protects against a buggy or malicious client, and against an answer that is attached to the wrong question (another order, another user or client, a question already answered, or no question at all).

Prompt injection is handled by the human. The confirmation dialog shows the exact order and the reason, so the human can see what will happen. The model cannot skip the dialog.

The `orders` scope of the `eshop-mcp` client is not limited to cancel: the exchanged token can also read and create orders. It cannot ship, because Ordering.API refuses a delegated token there, and it can cancel only for a `support` user. The server exposes only cancel.

Not covered: a human who confirms without reading, and an attacker who controls the MCP client on the developer machine.

## Known limitations

- **Data Protection keys are per machine and user.** The default key ring is not shared. On Windows it is kept under `%LOCALAPPDATA%`, so a restart on the same machine keeps the keys. A signed state that comes from another machine or replica is refused. The user asks again. A multi-instance setup needs a shared key ring.
- **The startup guard does not detect column-only grants.** A role that has INSERT or UPDATE on single columns only would pass the table-level check. The role made by `eval/mcp/create-readonly-role.sql` has SELECT only.
- **Totals differ from the eShop code.** eShop `Order.GetTotal()` ignores the item discount. `get_order` subtracts it. Only one seeded order (9015) has a discount.
- **Used confirmations are remembered in memory.** A restart or a second replica does not know which states were already used. The order is re-checked, so a second cancel of a cancelled order is blocked by its status.
- **No retry for cancel.** `AddServiceDefaults` gives every HttpClient a retry policy. The Ordering client keeps the timeout and the circuit breaker but has retries switched off for PUT, so one cancel sends one request. A failed call is reported, not retried. Ordering can hide a failed command behind a 500, so the message may only say "Ordering service error". After a timeout the state is unknown: the message says so and tells the user to check with `get_order`.
- **Roles, not scopes.** There is one scope, `eshop-mcp`, and the server checks the audience and the role, not the scope. A call that the role does not allow gets an MCP error, not `403 insufficient_scope` with the scope to ask for (the MCP specification says a server SHOULD send that). This is a deliberate choice for two users and one role. With scopes it could be `catalog.read` for `search_catalog`, `orders.read` for the other read tools and `orders.cancel` for `cancel_order`, and the client would ask for `orders.cancel` only when it needs it.
- **Pre-registered clients only.** There is no Dynamic Client Registration and no Client ID Metadata Documents.
- **Local use only.** No TLS on the MCP port, so the token travels over plain HTTP on localhost. The `claude-code` client and its fixed callback port are for development.
