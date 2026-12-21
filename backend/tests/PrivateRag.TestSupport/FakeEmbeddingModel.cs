namespace PrivateRag.TestSupport;

using PrivateRag.Application.Embeddings;

/// <summary>
/// Deterministic, dependency-free <see cref="IEmbeddingModel"/> for tests (work item 4.4).
/// Each lower-case word hashes to one dimension (signed); the vector is L2-normalised, so
/// texts sharing words get high cosine similarity. No network, no randomness.
/// </summary>
public sealed class FakeEmbeddingModel : IEmbeddingModel
{
    private readonly List<IReadOnlyList<string>> _batches = [];
    private readonly List<EmbeddingPurpose> _purposes = [];

    public FakeEmbeddingModel(string modelId = "fake-embed", int dimensions = 1024, string provider = "fake", string normalization = "l2")
    {
        ModelId = modelId;
        Dimensions = dimensions;
        Provider = provider;
        Normalization = normalization;
    }

    public string ModelId { get; }

    public string Provider { get; }

    public int Dimensions { get; }

    public string Normalization { get; }

    /// <summary>When set, the next calls throw this exception before returning vectors.</summary>
    public Func<int, Exception?>? FailOnCall { get; set; }

    /// <summary>Artificial delay per call, cancelled by the caller's token.</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Answer for <see cref="CheckHealthAsync"/>.</summary>
    public bool Reachable { get; set; } = true;

    public int CallCount { get; private set; }

    public IReadOnlyList<IReadOnlyList<string>> Batches
    {
        get
        {
            lock (_batches)
            {
                return _batches.ToList();
            }
        }
    }

    /// <summary>The <see cref="EmbeddingPurpose"/> of every <see cref="EmbedAsync"/> call, in order.</summary>
    public IReadOnlyList<EmbeddingPurpose> Purposes
    {
        get
        {
            lock (_purposes)
            {
                return _purposes.ToList();
            }
        }
    }

    public async Task<IReadOnlyList<float[]>> EmbedAsync(
        IReadOnlyList<string> inputs,
        EmbeddingPurpose purpose,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        CallCount++;
        lock (_batches)
        {
            _batches.Add(inputs.ToList());
        }

        lock (_purposes)
        {
            _purposes.Add(purpose);
        }

        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        var failure = FailOnCall?.Invoke(CallCount);
        if (failure is not null)
        {
            throw failure;
        }

        return inputs.Select(Embed).ToList();
    }

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(Reachable);

    /// <summary>The vector <see cref="EmbedAsync"/> produces for <paramref name="text"/>.</summary>
    public float[] Embed(string text)
    {
        var vector = new float[Dimensions];
        foreach (var token in Tokenize(text))
        {
            var hash = Fnv1a(token);
            var index = (int)(hash % (ulong)Dimensions);
            vector[index] += ((hash >> 63) & 1) == 0 ? 1f : -1f;
        }

        var norm = MathF.Sqrt(vector.Sum(value => value * value));
        if (norm > 0)
        {
            for (var i = 0; i < vector.Length; i++)
            {
                vector[i] /= norm;
            }
        }
        else
        {
            vector[0] = 1f;
        }

        return vector;
    }

    public static IEnumerable<string> Tokenize(string text) =>
        text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => new string(token.Where(char.IsLetterOrDigit).ToArray()))
            .Where(token => token.Length > 0);

    private static ulong Fnv1a(string token)
    {
        var hash = 14695981039346656037UL;
        foreach (var c in token)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }
}
