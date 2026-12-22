namespace PrivateRag.Application.Evaluation;

/// <summary>Retrieval and latency metrics of the evaluation harness (ADR-0012). Pure functions.</summary>
public static class MetricsMath
{
    /// <summary>
    /// Share of items whose first relevant result is ranked at or above <paramref name="k"/>.
    /// A <c>null</c> rank is a miss. <c>null</c> when there are no items.
    /// </summary>
    public static double? RecallAt(IEnumerable<int?> ranks, int k)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        var all = ranks.ToList();
        return all.Count == 0 ? null : all.Count(rank => rank is not null && rank <= k) / (double)all.Count;
    }

    /// <summary>Mean reciprocal rank: 1/rank of the first relevant result, 0 for a miss. <c>null</c> when empty.</summary>
    public static double? Mrr(IEnumerable<int?> ranks)
    {
        ArgumentNullException.ThrowIfNull(ranks);
        var all = ranks.ToList();
        return all.Count == 0 ? null : all.Sum(rank => rank is null ? 0d : 1d / rank.Value) / all.Count;
    }

    /// <summary>Share of items that passed (<paramref name="passed"/> of <paramref name="total"/>). <c>null</c> when empty.</summary>
    public static double? Rate(int passed, int total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(passed);
        return total <= 0 ? null : passed / (double)total;
    }

    /// <summary>Share of <paramref name="items"/> that pass. <c>null</c> when empty.</summary>
    public static double? Share<T>(IEnumerable<T> items, Func<T, bool> passed)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(passed);
        var all = items.ToList();
        return all.Count == 0 ? null : all.Count(passed) / (double)all.Count;
    }

    /// <summary>
    /// Nearest-rank percentile (p in (0, 100]), e.g. p95 of <c>[100, 200, 300]</c> is 300. <c>null</c> when empty.
    /// </summary>
    public static double? Percentile(IEnumerable<long> values, double p)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(p);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(p, 100);
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
        {
            return null;
        }

        var rank = (int)Math.Ceiling(p / 100 * sorted.Count);
        return sorted[Math.Clamp(rank, 1, sorted.Count) - 1];
    }
}
