# Threat model – Matrix Pilot (language model)

Scope: Matrix Pilot, the chat copilot (D-88, [matrix-pilot.md](matrix-pilot.md)) – `/api/v1/pilot…`, its tools and the
chat model. General platform security (authentication, antiforgery, roles, rate limits) is in [security.md](security.md).
The research assistant (removed 2026-11-15, D-63) and the old autonomous Pilot (removed 2026-12-06) are gone; the shared
model layer (`ILanguageModel`) is configured but used by no feature.

## Matrix Pilot (AMIR-73: read-only tools, administrators only)

Assets at risk: users' portfolios, chats and other private data, the model API key, provider budget.

| Threat | Control (outside the model) |
|---|---|
| Use by non-administrators | `PilotController` requires `Policies.Administrator` (status checked per request); the button is cosmetic. |
| Cross-user access | Tools call the owner-scoped services as the signed-in user; no tool takes a user id; another user's portfolio or optimization id is "not found" (test `Tools_AreOwnerScoped_AnotherUsersPortfolioIsNotFound`). Chats are filtered by owner (another user's id → 404, `Conversations_ArePrivateToTheirOwner`). |
| The model raises its authority or changes data | Only registered tools run, by name; unknown tools are refused and recorded (`UnknownToolAndBadArguments_BecomeErrorsTheModelCanRead`); every tool of this phase only reads. From AMIR-75 tools that save, create or trade only prepare an action that the owner confirms in a separate request. |
| Prompt injection through news, names or tool output | Instructions say tool results and news are data; nothing the model says can change data in this phase, and later changes need the owner's own confirmation. |
| Fabricated numbers | Instructions require every number to come from a tool result; the chat shows every tool call with its exact result so figures can be checked; answers are labelled AI-written. Not enforced mechanically – a residual risk. |
| Runaway cost or loops | ≤ 6 model calls and ≤ 12 tool calls per message, 160 s per answer, tool results ≤ 12,000 characters, history ≤ 60 entries, `Expensive` rate limit, administrators only. |
| Model failure, malformed output, refusal | Recorded by Matrix as "Pilot could not answer: …"; no substitute answer; left out of the history sent next time. |
| Chain-of-thought exposure | None requested or stored; only the messages, tool calls and results are kept. |
| Secret exposure | `OPENAI_API_KEY` only as environment (`Pilot__ApiKey`), sent only in the `Authorization` header to OpenAI, never logged (status codes only), never in responses or the browser. |

## What leaves the application

With `PILOT_PROVIDER=OpenAI` and a key: the user's messages, Matrix's instructions and the tool results Pilot reads –
portfolio names and figures, holdings, saved optimizations, catalogue data, watchlist, news headlines and provider
summaries – go to OpenAI. This is the user's financial data: state it in the privacy notice and use an account with a
data-processing agreement before anyone but administrators gets access (see [launch-readiness.md](launch-readiness.md)).

## Residual risks

A model can still misread a tool result or state a number that is not in it (users can unfold the tool results to check);
it may draw on memorised knowledge of companies; chats are kept until deleted (no retention limit yet); a provider outage
leaves Pilot without answers until it recovers.
