using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PortfolioOptimizer.Application.Abstractions;
using PortfolioOptimizer.Domain;

namespace PortfolioOptimizer.Application.MarketData;

/// <summary>
/// Merges a listing's freshly retrieved figures into its stored ones without losing history (AMIR-41) and writes only
/// what changed (AMIR-53). Pure: changes only the rows it is given and returns the new rows to add.
/// <list type="bullet">
/// <item>same value and currency as the current row → nothing is written (the fetch state records the confirmation);</item>
/// <item>a different value or currency → the current row is superseded (<see cref="FundamentalFact.SupersededAtUtc"/> = now)
/// and a new current row is added (a restatement or correction by the source);</item>
/// <item>a period not stored yet → a new row;</item>
/// <item>a stored period the source no longer returns (within the fetched part) → kept, marked once with
/// <see cref="FundamentalFact.MissingSinceUtc"/>; the mark is cleared when the period comes back.</item>
/// </list>
/// A row that is closed (superseded) or marked missing first gets its last confirmation written to
/// <see cref="FundamentalFact.RetrievedAtUtc"/>: the previous successful fetch of its part, which returned it unchanged.
/// So "last confirmed" is exact for every closed row, and for an open row it is the part's last retrieval in the fetch
/// state (<see cref="LastConfirmed"/>). Values are rounded to the stored precision first, so an unchanged figure is never
/// mistaken for a restatement.
/// </summary>
public static class FundamentalsHistory
{
    /// <summary>Decimal places stored for <see cref="FundamentalFact.Value"/> (numeric(28, 8)).</summary>
    public const int StoredDecimals = 8;

    public sealed record MergeResult(IReadOnlyList<FundamentalFact> Added, int Unchanged, int Superseded, int Missing, int Returned)
    {
        /// <summary>True when the merge changed or added rows (otherwise nothing is written).</summary>
        public bool Changed => Added.Count + Superseded + Missing + Returned > 0;
    }

    /// <param name="current">The listing's current rows of this source within the fetched part (no <see cref="FundamentalFact.SupersededAtUtc"/>).</param>
    /// <param name="previousConfirmation">
    /// The previous successful retrieval of a row's part (fetch state, before this fetch); null if unknown.
    /// </param>
    public static MergeResult Merge(int assetId, string source, IReadOnlyList<FundamentalFact> current,
        IEnumerable<ProviderFundamentalFact> incoming, DateTime now, Func<FundamentalFact, DateTime?>? previousConfirmation = null)
    {
        var stored = current.Where(f => f.SupersededAtUtc is null)
            .ToDictionary(f => (f.Concept, f.PeriodType, f.PeriodEnd));
        var added = new List<FundamentalFact>();
        var seen = new HashSet<(string, string, DateOnly)>();
        int unchanged = 0, superseded = 0, missing = 0, returned = 0;

        void Close(FundamentalFact row)
        {
            // An open, present row was returned unchanged by every fetch of its part since it was last written.
            if (row.MissingSinceUtc is null && previousConfirmation?.Invoke(row) is { } prev && prev > row.RetrievedAtUtc && prev <= now)
                row.RetrievedAtUtc = prev;
        }

        foreach (var f in Normalize(incoming))
        {
            var key = (f.Concept, f.PeriodType, f.PeriodEnd);
            seen.Add(key);
            if (stored.TryGetValue(key, out var row))
            {
                if (row.Value == f.Value && row.Currency == f.Currency)
                {
                    if (row.MissingSinceUtc is not null)
                    {
                        // Back after a gap: open again, confirmed now (the gap itself is not kept).
                        row.MissingSinceUtc = null;
                        row.RetrievedAtUtc = now;
                        returned++;
                    }
                    else unchanged++;
                    continue;
                }
                Close(row);
                row.SupersededAtUtc = now;
                superseded++;
            }
            added.Add(new FundamentalFact
            {
                AssetId = assetId, Source = source, Concept = f.Concept, PeriodType = f.PeriodType, PeriodEnd = f.PeriodEnd,
                Value = f.Value, Currency = f.Currency, RetrievedAtUtc = now, FirstSeenAtUtc = now,
            });
        }
        foreach (var (key, row) in stored)
        {
            if (seen.Contains(key) || row.MissingSinceUtc is not null) continue;
            Close(row);
            row.MissingSinceUtc = now;
            missing++;
        }
        return new MergeResult(added, unchanged, superseded, missing, returned);
    }

    /// <summary>
    /// When the source last reported a row's value: its own <see cref="FundamentalFact.RetrievedAtUtc"/> once it is closed
    /// or missing, otherwise the later of that and the last retrieval of its part.
    /// </summary>
    public static DateTime LastConfirmed(FundamentalFact row, DateTime? partRetrievedAtUtc) =>
        row.SupersededAtUtc is not null || row.MissingSinceUtc is not null || partRetrievedAtUtc is not { } at || at < row.RetrievedAtUtc
            ? row.RetrievedAtUtc : at;

    /// <summary>
    /// Fingerprint of a response part (SHA-256 over its sorted, rounded figures): equal fingerprints mean the source
    /// returned exactly what is stored, so the stored rows need not even be read.
    /// </summary>
    public static string Fingerprint(IEnumerable<ProviderFundamentalFact> facts)
    {
        var lines = Normalize(facts)
            .Select(f => string.Join('|', f.Concept, f.PeriodType, f.PeriodEnd.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                f.Value.ToString(CultureInfo.InvariantCulture), f.Currency ?? ""))
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    /// <summary>Rounded to the stored precision; a period the source repeats within one response counts with its last value.</summary>
    private static IEnumerable<ProviderFundamentalFact> Normalize(IEnumerable<ProviderFundamentalFact> facts) =>
        facts.GroupBy(f => (f.Concept, f.PeriodType, f.PeriodEnd)).Select(g => g.Last())
            .Select(f => f with { Value = Math.Round(f.Value, StoredDecimals, MidpointRounding.AwayFromZero) });
}
