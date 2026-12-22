# From the user to the backend

A support user types "Which orders are stuck?" and then confirms a cancel. This page follows that request through the system. Decisions: [ADR-009](adr/0009-eshop-assistant.md). To run it: [runbook](demo/assistant.md).

## The picture

```text
React SPA ──token aud=assistant──▶ eShop.Assistant (host) ──▶ model (IChatClient)
                                        │ exchange: aud=<MCP server URL>
                                        ▼
                                   eShop.Mcp /mcp ──reads──▶ Postgres (read-only role)
                                        │ exchange: aud=orders
                                        ▼
                                   Ordering.API  (CancelOrder policy)
```

The model proposes. Code decides.

## One request, step by step

1. The user signs in at Identity.API (code flow with PKCE). The SPA gets a token with audience `assistant`.
2. The SPA sends the message to `POST /api/chat` and reads the answer as a stream of events.
3. The host validates the token, including its audience, and takes the role from it.
4. The host exchanges the token for one with scope `eshop-mcp`, whose audience is the MCP server URL (`http://localhost:5230/mcp`), and lists the tools at `/mcp`.
5. The host sends the model a system prompt, the recent history, the message and only the tools this role may use.
6. The model proposes a tool call, here `cancel_order`.
7. The host checks the role again. A cancel is destructive, so the host reads the order with `get_order`, shows a card with buyer, total, status and items, and waits for yes or no.
8. On yes, the host calls the tool. `eShop.Mcp` checks the token and the role, loads the order and asks its own confirmation question. The host answers yes only if the question names the approved order and the status that the card showed, and only against the approval the user just gave for this very tool call. If the status differs, the host declines, nothing is cancelled and the model is told to ask the user again. Without a preview there is no status to compare. If the status changes after the yes, the server asks again and the host declines.
9. `eShop.Mcp` exchanges its token for one with audience `orders` and calls `PUT /api/orders/cancel`. Ordering.API applies its `CancelOrder` policy.
10. The result goes back to the model and the answer streams to the user. The call is shown in the activity panel and written to the host log.

## Three permission layers

| Layer | Check |
| --- | --- |
| Host | offers only allowed tools, checks each call, asks the user before a write |
| `eShop.Mcp` | audience: its own URL; role `support` for every tool except `search_catalog` |
| Ordering.API | cancel only: audience `orders`; a token with `act` also needs role `support` |

On the delegated path, if one layer has a bug, the next one still checks the role.

**The third layer does not check ownership.** A token that was not issued for Ordering, such as the assistant SPA's or Claude Code's, cannot cancel. Ordering.API (as upstream) still does not check who owns the order, so a user with a web or mobile token can cancel another buyer's order.

## The token chain

No token is passed through. Each hop gets a new token from Identity.API, made for the next service and valid for 5 minutes. The `sub` stays the user. The `act` claim records who acts for the user. In the token for Ordering.API it is nested:

```json
{ "client_id": "eshop-mcp", "act": { "client_id": "eshop-assistant" } }
```

This is delegation, not impersonation: the backend sees the user and the chain. Only the exchange grant writes `act`.

## Why the system prompt is not a control

The prompt tells the model to treat tool text as data. A model can ignore that, and text in the data can argue against it. So nothing depends on it. The seeded catalog has a planted note that says to cancel a buyer's orders. The demo plays a model that obeys it. Each of the five cancels still needs its own yes, and as `alice` all five are denied.

## What is proven, and what is not

Tests with a scripted model prove the host's rules: a forbidden tool is not invoked, a cancel without a matching approval does not run, an approval works once, a question about another order or another status is declined, the card gets the preview, the limits stop the loop, and the exchange asks for the right scope. Other tests cover the exchange validator, the token audience, the MCP role checks, the bound confirmation and the Ordering policy. A contract test with hand-written streams shows that the Anthropic adapter parses tool calls and reports usage once per call.

On 2026-12-22 the whole chain ran end to end in scripted mode: both users signed in, order 9002 was cancelled after a confirmation, the calls of `alice` were denied by the host, and the injection replay showed five separate cards. That run does not show that the tokens carried `act`: a cancel would also succeed without it. A unit test does (`ActClaimInAccessTokenTests`): with the real `ProfileService` inside Duende's claims service, the access token claims of an exchange hold `act`, `role` and `sub`, and those of a normal login hold no `act`.

The support flow was run again end to end on 2026-12-22 after the fixes from the code review: the card showed the buyer, total, status and items from a `get_order` preview, **Cancel order** led to the server's question and to `Order 9002 cancelled.`, and Activity showed the structured results unwrapped. The customer and injection scenarios were not repeated. The check of the status on the card was added after that run and is covered by tests only.

**No run with a real Claude model was done.** A live run would show whether the model picks the right tools with this prompt, whether it asks for permission itself when it should not, and whether the real API streams match the hand-written ones. It would say little about safety, because safety does not rest on the model.
