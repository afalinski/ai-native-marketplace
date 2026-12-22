# ADR-009: A chat assistant that acts for the signed-in user

- Status: Accepted
- Date: 2026-12-22

## Context

A support user should ask in a chat which orders are stuck and cancel one. The model reads data that other people wrote, so a prompt injection can make it propose any call. The design must hold when the model is wrong or hijacked. The user's identity must reach the backend for writes.

`eShop.Mcp`, the eShop services and Identity.API already existed. This stage adds a host (`src/eShop.Assistant`) and a React UI (`src/eShop.Assistant.UI`), and changes Identity.API, `eShop.Mcp` and Ordering.API.

The spec is `docs/superpowers/specs/2026-11-17-eshop-assistant-design.md`. The plan is `docs/superpowers/plans/2026-11-19-eshop-assistant.md`.

## Decision

The model only proposes a tool call. The host, the MCP server and the backend decide.

- **D1. Users and roles, three layers.** Two development users: `support` (role `support`, all six tools; seeded only in Development) and `alice` (no role, `search_catalog` only). The host offers only allowed tools and checks every call again, from a configured role-to-tools list; an unknown tool is denied. `eShop.Mcp` requires role `support` on every tool except `search_catalog`, and on both prompts. Ordering.API has a `CancelOrder` policy on `PUT /api/orders/cancel`: every caller needs a token whose audience includes `orders`, and a token with an `act` claim also needs role `support`. The endpoint then lets only the order's buyer (`sub`) or a `support` caller cancel; anyone else gets 403 before any command is sent. Ordering.API checks the audience `orders` on all its routes, and a token with an `act` claim cannot call `PUT /api/orders/ship`.
- **D2. Token exchange (RFC 8693) at both hops.** The SPA token has audience `assistant`. The host exchanges it for scope `eshop-mcp`; it also sends that server's canonical URL as `resource` (RFC 8707, required by the MCP spec), and the URL is the audience of the token. `eShop.Mcp` exchanges it for `orders`. One extension grant validator in Identity.API checks which client may go from which audience to which scope, keeps `sub`, adds a nested `act` claim and issues a 5 minute token. `eShop.Mcp` publishes protected resource metadata (RFC 9728) and no longer cancels with its own client credentials.
- **D3. Agent loop.** `IChatClient` with function invocation, over the official Anthropic SDK. Each tool is wrapped by the host, which does the policy check, the audit log, the approval wait and the result size cap.
- **D4. Confirmation of `cancel_order`.** The host first reads the order with `get_order`, through the same policy as any call of the user (limit 10 seconds), and shows a card with buyer, total, status and items; the preview goes to the card, not to the model. If the read fails, the card says so. No answer, "no", expiry (5 minutes) or a closed stream means the tool is not called. After "yes" the server asks its own question, and the question carries the tool, order id and status as structured data in `_meta` (`io.github.afalinski.eshop/cancel`). The host reads these, never the message, which is text for a human. It accepts only if they name the approved tool and order and the status that the card showed, and an unused approval exists for this very call: the same user, conversation, tool call, tool, order and reason. Missing or malformed data is declined. If the data holds another status, the host declines, nothing is cancelled, and the model is told that the status differs from the card and to ask the user again. If the preview could not be read, there is no status to compare. An approval is used once: if the status changes after the yes, the server asks again and the host declines. Tool calls run one after another, so a conversation has at most one pending card. Approvals are kept in memory.
- **D5. Model and limits, in configuration.** `claude-sonnet-5-5`; 8 model calls and 30,000 tokens per user message; 1,024 output tokens per call; the last 20 messages of history; tool results cut to 8,000 characters; 60 seconds per model call; 10 messages per user per minute; 20 conversations per user, each dropped after 2 hours idle. A user message has at most 4,000 characters (`MaxMessageChars`); a longer one gets 400 before the stream starts, because the token budget is checked before a call and so cannot bound the input of that call. The host checks these limits at start and does not run with a missing or absurd one; the two conversation limits have defaults (20 and 120 minutes), and a value out of range stops the host. The model id was not exercised live, because there was no live run.
- **D6. React SPA.** Vite, React and TypeScript. Login with code flow and PKCE; the token stays in memory. The stream is read with `fetch`, because `EventSource` cannot send the `Authorization` header. The UI shows the tool calls with their decisions, the card and the mode.
- **D7. System prompt.** One embedded file, `Prompts/system.md`, filled with the user's role and the allowed tools.

**The system prompt is guidance, not a security control.** The model can ignore it. No test or demo relies on it for safety.

Without a Claude key, and only in Development, the host runs scripted demo scripts and says so in the UI and in `GET /api/info`.

### Rejected

| Question | Rejected | Why |
| --- | --- | --- |
| Agent loop | own loop on the Anthropic SDK | more code, no gain for policy |
| Agent loop | Claude API MCP connector | the policy would leave the host, and localhost is not reachable from Anthropic |
| Identity | BFF with resource indicators | still needs the second exchange, with more moving parts |
| Identity | client credentials plus a user claim | the backend would trust the MCP server, so an injection gets the server's rights |
| Users | a customer with their own orders only | needs per-owner filtering in the read tools |
| Confirmation | a card from the server's question only | the host would rely on the server to ask |

### Rulings of the plan

- `ProfileService` adds `role` from the Identity database for every grant, the exchange included. This replaces "copy the role from the incoming token": less code, and a removed role takes effect at the next exchange.
- The target of an exchange is requested with `scope`. The `audience` parameter is not used.
- The 60 second timeout is per model call. The approval wait does not count, otherwise every approval would time out.
- Without `Mcp:Url` the host has no tools.
- The new projects are in `eShop.slnx` and `eShop.Web.slnf`. `eShop.Mcp` and its tests were at first in `eShop.slnx` only; they were added to the filter after the code review, so CI runs them.

### Changes during implementation

- `Microsoft.Extensions.AI` is 10.11.0, not 11.0.0. Version 11 forced a repo-wide upgrade of a core logging package.
- A timeout wrapper around the model client was added, because the SDK timeout does not cover a stream that stalls.
- The server does not list tools the user may not call. The host adds a hidden placeholder for each missing tool it knows, so that a call to one is still denied, shown and logged. A missing destructive tool is denied without asking the user.
- The approval gate returns only yes or no, so the model cannot tell a refusal from an expiry.
- One 5 minute window covers both the answer and its use. A very late yes can end in "not cancelled".
- The MCP token was at first issued for the logical name `eshop-mcp`, and a middleware in Identity.API dropped the `resource` parameter that Duende rejected. After the code review the API resource is named by the server URL and the middleware is gone.
- Exception text is not sent to the model or the client, except messages written for the model. A failed destructive call says that the outcome is unknown.
- The host first matched the text of the server's question to bind it to the approval. After a review it reads the structured data of D4, so the message can be reworded and text in an order cannot pose as the question.
- The UI was redesigned under the name "AI-native Marketplace". The activity panel is closed by default. Markdown from the model is rendered without images and without raw HTML. Links are not clickable: an `http` or `https` link is shown as text with its full address, because one click could carry data out.

## Consequences

- An injected instruction can do no more through the assistant than the signed-in user can, and each cancel needs a human yes.
- Identity.API now holds a custom grant. It is the only writer of `act`, so it is part of the security boundary.
- **No live model run.** Behaviour was checked with scripted models, in tests and end to end on 2026-12-22. The support flow was run again end to end on 2026-12-22 after the fixes from the code review; the changes made after that run (the status check and structured data of D4, the Ordering audience and buyer checks, the links) are covered by tests only. It is not known how Claude behaves with this prompt and these tools. A contract test (`AnthropicContractTests`) feeds the adapter hand-written Messages API streams: tool calls are parsed, and usage is reported once per model call, so the token budget does not over-count. Cache token fields, a stream that fails midway and the real API are not covered. The planned experiment E15 was not done.
- **`act` is proven by a unit test, not by the live run.** `ActClaimInAccessTokenTests` takes the subject that Duende makes from the exchange grant's result, runs the real `ProfileService` inside Duende's `DefaultClaimsService`, and finds `act` (as JSON), `role` and `sub` in the access token claims; a normal login gets no `act`. It does not sign a JWT, and the grant validator has its own tests. The end-to-end cancel does not prove `act`: it would also succeed with a token that lost it.
- **In memory, single instance.** Approvals, conversations (bounded per user, with an idle limit) and the rate limit are lost on restart and are not shared.
- **Reads are not scoped per user.** Read tools use the shared read-only database role. `support` reads every order by design.
- **The backend checks ownership on cancel only.** Only the buyer or `support` can cancel, and Ordering.API accepts only tokens with audience `orders`. Upstream gaps remain: `GET /api/orders/{id}` returns any order to any such token, `POST /api/orders` takes the user id from the request body and `PUT /api/orders/ship` has no role check for a user's own token. Basket.API and Webhooks.API check their own audience (`basket`, `webhooks`), so they refuse the assistant and MCP tokens; for that, Identity.API now lists each scope on its API resource.
- **Roles, not scopes.** `eShop.Mcp` authorizes by role with one scope, `eshop-mcp`. It has no per-tool scopes and no `403 insufficient_scope` step-up (a SHOULD in the MCP specification). That is enough for two users; see [the server README](../../src/eShop.Mcp/README.md#known-limitations).
- **Duende license.** Resource indicators are an Enterprise Edition feature of Duende IdentityServer. Without a key it works for development and testing and logs a message; the trial-mode message warns that a future version may require a restart or a key after a request threshold.
- A turn that hits a limit or fails is not stored in the history, even if a tool already ran in it.
- A tool name that no role knows is rejected by the function invocation layer, without a trace entry or an audit line.
- The token budget is checked before each call, so one call can go over it.
- MCP resources are read-only documents and are not limited by role: any valid token for the MCP server can read them. The prompts need role `support`, because they name support-only tools.
- Not production: plain HTTP between local services, no vault, no refresh tokens for the assistant SPA, no UI end-to-end tests.

## Why

The model should only propose. Every decision that matters stays in code I can test: which tools a role may see, when a person must confirm, and how much a turn may spend. A prompt injection then can't do more than the signed-in user could do by hand. I used token exchange on both hops instead of passing the user's token along, because the MCP spec says a server must not forward tokens it received, and because I want each service to know who the user is and that the call came through the assistant (`act`). The backend still checks the rights itself, so the host is not the only wall. Two users were enough to show the difference, one who can cancel and one who can't, without building per-customer data scoping. I wanted to run and show it locally without paying for an API key, so the scripted mode is a first-class path, not a test hack. The system prompt is in a file I can read and change, but I don't count on it for safety.
