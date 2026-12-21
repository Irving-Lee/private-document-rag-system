namespace PrivateRag.Application.Search;

/// <summary>One fused chunk. Ranks are 1-based; null when the chunk is not in that list.</summary>
public sealed record FusedHit(Guid ChunkId, double Score, int? VectorRank, int? KeywordRank)
{
    public string MatchMode => (VectorRank, KeywordRank) switch
    {
        (not null, not null) => SearchMatchModes.Both,
        (not null, null) => SearchMatchModes.Vector,
        (null, not null) => SearchMatchModes.Keyword,
        _ => throw new InvalidOperationException("A fused hit comes from at least one ranked list.")
    };
}

/// <summary>
/// Reciprocal Rank Fusion (ADR-0009, D2): score = Σ 1 / (k + rank) over the lists that
/// contain the chunk. Only ranks are used, so cosine distances and ts_rank never need
/// calibration. Ties break on the best (smallest) rank, then on chunk id, so results are stable.
/// </summary>
public static class ReciprocalRankFusion
{
    public static IReadOnlyList<FusedHit> Fuse(
        IReadOnlyList<Guid> vectorRanked,
        IReadOnlyList<Guid> keywordRanked,
        int k,
        int take)
    {
        ArgumentNullException.ThrowIfNull(vectorRanked);
        ArgumentNullException.ThrowIfNull(keywordRanked);
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(take, 0);

        var hits = new Dictionary<Guid, FusedHit>();

        AddRanks(vectorRanked, k, isVector: true, hits);
        AddRanks(keywordRanked, k, isVector: false, hits);

        return hits.Values
            .OrderByDescending(hit => hit.Score)
            .ThenBy(hit => BestRank(hit))
            .ThenBy(hit => hit.ChunkId)
            .Take(take)
            .ToList();
    }

    private static void AddRanks(IReadOnlyList<Guid> ranked, int k, bool isVector, Dictionary<Guid, FusedHit> hits)
    {
        var seen = new HashSet<Guid>();
        for (var i = 0; i < ranked.Count; i++)
        {
            var id = ranked[i];
            if (!seen.Add(id))
            {
                continue;
            }

            var rank = i + 1;
            var score = 1.0 / (k + rank);
            hits[id] = hits.TryGetValue(id, out var existing)
                ? isVector
                    ? existing with { Score = existing.Score + score, VectorRank = rank }
                    : existing with { Score = existing.Score + score, KeywordRank = rank }
                : isVector
                    ? new FusedHit(id, score, rank, null)
                    : new FusedHit(id, score, null, rank);
        }
    }

    private static int BestRank(FusedHit hit) =>
        Math.Min(hit.VectorRank ?? int.MaxValue, hit.KeywordRank ?? int.MaxValue);
}
