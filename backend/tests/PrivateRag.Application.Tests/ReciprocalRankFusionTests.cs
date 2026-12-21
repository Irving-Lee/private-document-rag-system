namespace PrivateRag.Application.Tests;

using PrivateRag.Application.Search;

/// <summary>Work item 4.7: RRF order, scores, ties, empty lists (ADR-0009, D2).</summary>
public sealed class ReciprocalRankFusionTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid D = new("00000000-0000-0000-0000-00000000000d");

    [Fact]
    public void Chunk_in_both_lists_ranks_first()
    {
        var fused = ReciprocalRankFusion.Fuse([A, B], [B, C], k: 60, take: 10);

        Assert.Equal([B, A, C], fused.Select(hit => hit.ChunkId));
        var first = fused[0];
        Assert.Equal(1.0 / 62 + 1.0 / 61, first.Score, precision: 12);
        Assert.Equal(2, first.VectorRank);
        Assert.Equal(1, first.KeywordRank);
        Assert.Equal(SearchMatchModes.Both, first.MatchMode);
    }

    [Fact]
    public void Single_list_hits_get_one_reciprocal_and_their_mode()
    {
        var fused = ReciprocalRankFusion.Fuse([A, B], [], k: 60, take: 10);

        Assert.Equal([A, B], fused.Select(hit => hit.ChunkId));
        Assert.Equal(1.0 / 61, fused[0].Score, precision: 12);
        Assert.Equal(SearchMatchModes.Vector, fused[0].MatchMode);
        Assert.Null(fused[0].KeywordRank);

        var keywordOnly = ReciprocalRankFusion.Fuse([], [A, B], k: 60, take: 10);
        Assert.Equal(SearchMatchModes.Keyword, keywordOnly[0].MatchMode);
        Assert.Null(keywordOnly[0].VectorRank);
    }

    [Fact]
    public void K_changes_score_magnitude()
    {
        var smallK = ReciprocalRankFusion.Fuse([A], [], k: 1, take: 1).Single();
        Assert.Equal(0.5, smallK.Score, precision: 12);
    }

    [Fact]
    public void Empty_lists_give_no_hits()
    {
        Assert.Empty(ReciprocalRankFusion.Fuse([], [], k: 60, take: 10));
    }

    [Fact]
    public void Duplicate_in_one_list_is_counted_once_at_its_first_rank()
    {
        var fused = ReciprocalRankFusion.Fuse([A, B, A], [], k: 60, take: 10);

        Assert.Equal(2, fused.Count);
        Assert.Equal(1.0 / 61, fused[0].Score, precision: 12);
        Assert.Equal(1, fused[0].VectorRank);
    }

    [Fact]
    public void Equal_scores_break_on_best_rank_then_chunk_id()
    {
        // Rank 1 in one list each: same score. C has the smaller id.
        var fused = ReciprocalRankFusion.Fuse([D], [C], k: 60, take: 10);
        Assert.Equal([C, D], fused.Select(hit => hit.ChunkId));
        Assert.Equal(fused[0].Score, fused[1].Score, precision: 12);
    }

    [Fact]
    public void Take_limits_the_result()
    {
        var fused = ReciprocalRankFusion.Fuse([A, B, C, D], [D, C, B, A], k: 60, take: 2);
        Assert.Equal(2, fused.Count);
        Assert.Empty(ReciprocalRankFusion.Fuse([A], [B], k: 60, take: 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void K_must_be_positive(int k)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ReciprocalRankFusion.Fuse([A], [], k, 10));
    }
}
