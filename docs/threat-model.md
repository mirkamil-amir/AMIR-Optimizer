# Threat model – Matrix Pilot (language model)

Scope: Matrix Pilot, the chat copilot (D-88, [matrix-pilot.md](matrix-pilot.md)) – `/api/v1/pilot…`, its tools and the
chat model. General platform security (authentication, antiforgery, roles, rate limits) is in [security.md](security.md).
The research assistant (removed 2026-11-15, D-63) and the old autonomous Pilot (removed 2026-12-06) are gone; the shared
model layer (`ILanguageModel`) is configured but used by no feature.

## Matrix Pilot (D-88: read and analysis tools, actions after confirmation, administrators by default)

Assets at risk: users' portfolios, chats and other private data, the model API key, provider budget.

| Threat | Control (outside the model) |
|---|---|
| Use by users not allowed | `PilotController` requires `Policies.PilotUser`: approved (checked per request) and an administrator unless `Pilot__Access` is `ApprovedUsers`; the usage report stays `Policies.Administrator`; the button (`canUsePilot`) is cosmetic (`Access_IsAdministratorsUntilOpened_AndTheUsageReportStaysAdministratorsOnly`). |
| Cross-user access | Tools call the owner-scoped services as the signed-in user; no tool takes a user id; another user's portfolio or optimization id is "not found" (test `Tools_AreOwnerScoped_AnotherUsersPortfolioIsNotFound`). Chats are filtered by owner (another user's id → 404, `Conversations_ArePrivateToTheirOwner`). |
| The model raises its authority or changes data | Only registered tools run, by name; unknown tools are refused and recorded (`UnknownToolAndBadArguments_BecomeErrorsTheModelCanRead`); tools only read or compute unsaved drafts (D-80) – no tool stores a run or backtest, changes settings or trades (`AnalysisTools_RunBacktestAndCompare_AsUnsavedDrafts_StoringNothing`); a saved optimization is re-run as a draft before a backtest. Analysis requests pass the same validation as the API (`AnalysisTools_RefuseSavedRuns_BadSettings_AndOtherUsersPortfolios`). Tools that save, create or trade only prepare a `PilotAction`; it runs only on the owner's own request (`confirm`), which the model cannot make; claimed atomically so it runs once; another user's action → 404, expired → 409 (`PilotActionTests`). |
| Prompt injection through news, names or tool output | Instructions say tool results and news are data; nothing the model says can change data by itself: every change needs the owner's confirmation on a card whose title, facts and orders Matrix writes from stored data (not the model), so an injected instruction cannot hide what will happen. |
| Fabricated numbers | Instructions require every number to come from a tool result; the chat shows every tool call with its exact result so figures can be checked; answers are labelled AI-written. Not enforced mechanically – a residual risk. |
| Fabricated or foreign links | The panel renders text as React elements, never HTML; it links only app paths under `/portfolios/` that occur exactly in a tool result of the chat (`appPaths`, `pilot-text.test.ts`); other sites and garbled paths stay text. |
| Runaway cost or loops | ≤ 6 model calls and ≤ 12 tool calls per message, 160 s per answer, tool results ≤ 12,000 characters, history ≤ 60 entries, `Expensive` rate limit, one answer per user at a time, a Stop button, daily message and token limits per user counted apart from the chats (`DailyLimits_CountApartFromChats_AndAdministratorsSeeUsage`). |
| Runaway computation | Runs go through the app's own limits (≤ 500 stocks per Math Optimization, ≤ 150 and ≤ 2 active per user for ML, background lanes one job at a time); waits end 25 s before the answer's budget; drafts expire after 24 hours. |
| Model failure, malformed output, refusal | Recorded by Matrix as "Pilot could not answer: …"; no substitute answer; left out of the history sent next time. |
| Chain-of-thought exposure | None requested or stored; only the messages, tool calls and results are kept. |
| Secret exposure | `OPENAI_API_KEY` only as environment (`Pilot__ApiKey`), sent only in the `Authorization` header to OpenAI, never logged (status codes only), never in responses or the browser. |

## What leaves the application

With `PILOT_PROVIDER=OpenAI` and a key: the user's messages, Matrix's instructions and the tool results Pilot reads –
portfolio names and figures, holdings, saved and draft optimizations, backtest figures, catalogue data, watchlist, news headlines and provider
summaries – go to OpenAI. This is the user's financial data: state it in the privacy notice and use an account with a
data-processing agreement before anyone but administrators gets access (see [launch-readiness.md](launch-readiness.md)).

## Residual risks

A model can still misread a tool result or state a number that is not in it (users can unfold the tool results to check);
it may draw on memorised knowledge of companies; chats are deleted after 180 days without use; a provider outage
leaves Pilot without answers until it recovers.
