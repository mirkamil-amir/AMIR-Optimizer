namespace PortfolioOptimizer.Application.Abstractions;

/// <summary>A web page a web-search answer is based on.</summary>
public sealed record WebSource(string Url, string Title);

/// <summary>A web-search answer: text written from the pages found, and every page it cites.</summary>
public sealed record WebSearchResult(string Answer, IReadOnlyList<WebSource> Sources, string Provider, int InputTokens, int OutputTokens);

/// <summary>
/// Web search for Matrix Pilot (AMIR-79, D-89): names, tickers and facts about companies, always with their sources. Never a
/// source of prices or figures – those come only from Matrix's own stored data. Throws <see cref="LanguageModelException"/>
/// when the provider fails.
/// </summary>
public interface IWebSearch
{
    bool IsAvailable { get; }
    Task<WebSearchResult> SearchAsync(string question, CancellationToken ct);
}
