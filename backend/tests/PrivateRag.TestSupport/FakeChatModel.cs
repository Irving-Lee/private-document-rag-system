namespace PrivateRag.TestSupport;

using PrivateRag.Application.Chat;

/// <summary>
/// Deterministic, dependency-free <see cref="IChatModel"/> for tests (Phase 6). Records every
/// prompt; <see cref="Answer"/> decides the reply (default: the "not found" sentence).
/// </summary>
public sealed class FakeChatModel : IChatModel
{
    private readonly List<IReadOnlyList<ChatMessage>> _calls = [];

    public string ModelId { get; init; } = "fake-chat";

    /// <summary>Builds the reply from the prompt. Runs once per complete call and once per stream.</summary>
    public Func<IReadOnlyList<ChatMessage>, string>? Answer { get; set; }

    /// <summary>When set, every call throws this exception.</summary>
    public Exception? FailWith { get; set; }

    /// <summary>Answer for <see cref="CheckHealthAsync"/>.</summary>
    public bool Reachable { get; set; } = true;

    /// <summary>Artificial delay per call, cancelled by the caller's token (timeouts, Stop).</summary>
    public TimeSpan Delay { get; set; }

    /// <summary>Streamed pieces are this many characters long (splits words on purpose).</summary>
    public int ChunkSize { get; set; } = 7;

    public IReadOnlyList<IReadOnlyList<ChatMessage>> Calls
    {
        get
        {
            lock (_calls)
            {
                return _calls.ToList();
            }
        }
    }

    public int CallCount => Calls.Count;

    /// <summary>Temperatures passed to <see cref="CompleteAsync"/> (null = default).</summary>
    public List<double?> Temperatures { get; } = [];

    public async Task<string> CompleteAsync(IReadOnlyList<ChatMessage> messages, CancellationToken cancellationToken = default, double? temperature = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Record(messages);
        Temperatures.Add(temperature);
        if (Delay > TimeSpan.Zero)
        {
            await Task.Delay(Delay, cancellationToken);
        }

        if (FailWith is not null)
        {
            throw FailWith;
        }

        return Reply(messages);
    }

    public async IAsyncEnumerable<string> StreamAsync(
        IReadOnlyList<ChatMessage> messages,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Record(messages);
        if (FailWith is not null)
        {
            throw FailWith;
        }

        var answer = Reply(messages);
        for (var index = 0; index < answer.Length; index += ChunkSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return answer.Substring(index, Math.Min(ChunkSize, answer.Length - index));
        }
    }

    public Task<bool> CheckHealthAsync(CancellationToken cancellationToken = default) => Task.FromResult(Reachable);

    private string Reply(IReadOnlyList<ChatMessage> messages) =>
        Answer?.Invoke(messages) ?? PromptBuilder.NotFoundAnswer;

    private void Record(IReadOnlyList<ChatMessage> messages)
    {
        lock (_calls)
        {
            _calls.Add(messages.ToList());
        }
    }
}
