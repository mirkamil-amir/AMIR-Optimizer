# Threat model – Matrix Pilot (language model)

Scope: the language model and the features that call it. General platform security (authentication, antiforgery, roles,
rate limits) is in [security.md](security.md).

## Current state (2026-12-06)

No feature calls a language model. The research assistant was removed on 2026-11-15 (D-63) and the old Matrix Pilot – a
model that managed one paper portfolio on its own under a mandate (D-60) – on 2026-12-06 together with its records
(D-88). The shared model layer (`ILanguageModel`, `src/PortfolioOptimizer.Infrastructure/Llm`) remains, off by default
(`Agent:Llm:Provider = None`); its keys stay server-side and are never logged or returned.

## The new Matrix Pilot (planned, D-88)

A chat copilot that uses the app for its user through tools: read data and news, run Math and ML Optimizations and
backtests, compare them, and – after the owner's confirmation in the chat – save an optimization, create a portfolio or
execute a trade proposal. OpenAI; administrators only at first. Controls this design must keep (outside the model):

| Threat | Control |
|---|---|
| Cross-user access | Every tool calls the existing owner-scoped services as the signed-in user; no tool takes a user id; another user's id → 404 as in the API. |
| Unconfirmed changes or trades | Tools that save, create or trade only prepare an action; the server executes it after the owner confirms it in the chat (a separate request from the user, never from the model). |
| The model raises its authority | Only registered tools by name; no tool changes roles, settings, validation or audit; unknown tool requests are refused and logged. |
| Prompt injection through news or tool output | Tool output is data, never instructions; confirmation of any change comes from the user's own action, so injected text cannot trade. |
| Fabricated numbers | Figures come from tool results (platform calculations); the chat labels model-written text as such and never claims results. |
| Runaway cost or loops | Limits on tool calls, rounds and tokens per message, rate limiting, administrators only at first. |
| Secret exposure | Keys server-side only (`OPENAI_API_KEY` as environment); never in responses, logs or the browser bundle. |

## What leaves the application

Once the new Pilot is enabled: the user's chat messages and the tool results Pilot reads (portfolio figures, symbols,
optimization and backtest results, news metadata) go to the model provider. This is the owner's financial data: state it in
the privacy notice and use a provider tier with a data-processing agreement before real users get access (see
[launch-readiness.md](launch-readiness.md)).
