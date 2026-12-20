namespace PrivateRag.Application.Chunks;

/// <summary>
/// Structure-aware chunker (ADR-0008). Text is parsed into headings, paragraphs, list runs
/// and tables (<see cref="StructureParser"/>); whole blocks are packed up to
/// <see cref="ChunkingOptions.TargetSize"/> without exceeding <see cref="ChunkingOptions.MaxSize"/>
/// once a chunk has content. Oversized blocks are split on sentence, word and (as a last resort)
/// character boundaries, never between the halves of a UTF-16 surrogate pair. Adjacent chunks
/// overlap by the previous chunk's trailing sentences unless the next chunk starts with a heading.
/// Every chunk carries the section path of its first block.
/// </summary>
public sealed class TextChunker : ITextChunker
{
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "prof", "inc", "ltd", "llc", "co", "corp", "st", "vs", "no", "nos",
        "approx", "dept", "fig", "ref", "sec", "art", "p", "pp", "e.g", "i.e", "u.s", "u.k", "etc",
    };

    private readonly record struct Segment(int Start, int End, string SectionPath, bool IsHeading);

    public IReadOnlyList<TextChunk> Split(string text, ChunkingOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var blocks = StructureParser.Parse(text, ChunkingOptions.MaxSectionPathLength);
        var segments = Expand(text, blocks, options.MaxSize);
        var chunks = Pack(text, segments, options);

        if (chunks.Count >= 2)
        {
            MergeSmallTrailingChunk(text, chunks, options);
        }

        return chunks;
    }

    // ------------------------------------------------------------------ segments

    private static List<Segment> Expand(string text, IReadOnlyList<TextBlock> blocks, int maxSize)
    {
        var segments = new List<Segment>();

        foreach (var block in blocks)
        {
            if (IsWhiteSpace(text, block.Start, block.End))
            {
                continue;
            }

            var isHeading = block.Kind == TextBlockKind.Heading;
            if (block.End - block.Start <= maxSize)
            {
                segments.Add(new Segment(block.Start, block.End, block.SectionPath, isHeading));
                continue;
            }

            foreach (var (start, end) in SplitLargeBlock(text, block, maxSize))
            {
                segments.Add(new Segment(start, end, block.SectionPath, isHeading));
            }
        }

        return segments;
    }

    private static List<(int Start, int End)> SplitLargeBlock(string text, TextBlock block, int maxSize)
    {
        // Keep table rows and list items whole: split between lines first.
        if (block.Kind is TextBlockKind.Table or TextBlockKind.ListItem)
        {
            return SplitByLines(text, block.Start, block.End, maxSize);
        }

        return SplitBySentences(text, block.Start, block.End, maxSize);
    }

    private static List<(int Start, int End)> SplitByLines(string text, int start, int end, int maxSize)
    {
        var result = new List<(int Start, int End)>();
        var groupStart = -1;
        var groupEnd = -1;
        var position = start;

        void Flush()
        {
            if (groupStart >= 0)
            {
                result.Add((groupStart, groupEnd));
                groupStart = groupEnd = -1;
            }
        }

        while (position < end)
        {
            var lineEnd = text.IndexOf('\n', position, end - position);
            if (lineEnd < 0)
            {
                lineEnd = end;
            }

            var lineContentEnd = lineEnd > position && text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
            var lineStart = position + (lineContentEnd - position - text.AsSpan(position, lineContentEnd - position).TrimStart().Length);
            var lineTrimEnd = lineStart + text.AsSpan(lineStart, lineContentEnd - lineStart).TrimEnd().Length;

            if (lineTrimEnd > lineStart)
            {
                if (lineTrimEnd - lineStart > maxSize)
                {
                    Flush();
                    result.AddRange(SplitBySentences(text, lineStart, lineTrimEnd, maxSize));
                }
                else
                {
                    if (groupStart >= 0 && lineTrimEnd - groupStart > maxSize)
                    {
                        Flush();
                    }

                    if (groupStart < 0)
                    {
                        groupStart = lineStart;
                    }

                    groupEnd = lineTrimEnd;
                }
            }

            position = lineEnd < end ? lineEnd + 1 : end;
        }

        Flush();
        return result;
    }

    /// <summary>Splits <c>[start, end)</c> into pieces of at most <paramref name="maxSize"/>,
    /// preferring sentence ends, then whitespace, then raw characters.</summary>
    private static List<(int Start, int End)> SplitBySentences(string text, int start, int end, int maxSize)
    {
        var result = new List<(int Start, int End)>();
        var position = SkipWhiteSpace(text, start, end);

        while (position < end)
        {
            var limit = position + maxSize;
            int cut;

            if (limit >= end)
            {
                cut = end;
            }
            else
            {
                cut = FindLastSentenceBoundary(text, position + 1, limit);
                if (cut <= position)
                {
                    cut = FindLastWhiteSpace(text, position + 1, limit);
                }

                if (cut <= position)
                {
                    cut = SnapBeforeSurrogate(text, limit);
                }
            }

            var pieceEnd = TrimEndWhiteSpace(text, position, cut);
            if (pieceEnd > position)
            {
                result.Add((position, pieceEnd));
            }

            var next = SkipWhiteSpace(text, pieceEnd, end);
            if (next <= position)
            {
                next = Math.Max(pieceEnd, position) + 1;
                if (next < end && char.IsLowSurrogate(text[next]) && char.IsHighSurrogate(text[next - 1]))
                {
                    next++;
                }
            }

            position = next;
        }

        return result;
    }

    // ------------------------------------------------------------------ packing

    private static List<TextChunk> Pack(string text, List<Segment> segments, ChunkingOptions options)
    {
        var chunks = new List<TextChunk>();
        var index = 0;
        var previousStart = -1;
        var previousEnd = -1;

        while (index < segments.Count)
        {
            var first = segments[index];
            var start = first.Start;
            var end = first.End;
            var path = first.SectionPath;
            var hasContent = !first.IsHeading;
            var next = index + 1;

            if (previousEnd > 0 && !first.IsHeading)
            {
                var overlap = FindOverlapStart(text, previousStart, previousEnd, options.OverlapSize);
                if (overlap >= 0 && overlap < start)
                {
                    start = overlap;
                }
            }

            while (next < segments.Count)
            {
                var segment = segments[next];
                var size = end - start;

                if (size >= options.TargetSize)
                {
                    break;
                }

                var added = segment.End - Math.Max(segment.Start, end);
                if (hasContent && size + added > options.MaxSize)
                {
                    break;
                }

                end = Math.Max(end, segment.End);
                hasContent |= !segment.IsHeading;
                next++;
            }

            if (!IsWhiteSpace(text, start, end))
            {
                chunks.Add(new TextChunk(
                    chunks.Count,
                    start,
                    end,
                    text[start..end],
                    path.Length == 0 ? null : path,
                    ChunkingOptions.EstimateTokens(end - start)));
                previousStart = start;
                previousEnd = end;
            }

            index = next;
        }

        return chunks;
    }

    private static void MergeSmallTrailingChunk(string text, List<TextChunk> chunks, ChunkingOptions options)
    {
        var last = chunks[^1];
        var previous = chunks[^2];
        var mergedLength = last.End - previous.Start;

        if (last.Length >= options.MinSize || mergedLength > options.MaxSize)
        {
            return;
        }

        chunks.RemoveAt(chunks.Count - 1);
        chunks[^1] = previous with
        {
            End = last.End,
            Text = text[previous.Start..last.End],
            TokenCount = ChunkingOptions.EstimateTokens(mergedLength),
        };
    }

    // ------------------------------------------------------------------ boundaries

    /// <summary>Start of the trailing sentences of <c>[previousStart, previousEnd)</c> used as overlap.</summary>
    private static int FindOverlapStart(string text, int previousStart, int previousEnd, int overlapSize)
    {
        if (overlapSize <= 0 || previousStart < 0)
        {
            return -1;
        }

        var minimum = Math.Max(previousStart, previousEnd - overlapSize);

        var boundary = FindFirstSentenceBoundary(text, minimum + 1, previousEnd);
        if (boundary > 0)
        {
            var start = SkipWhiteSpace(text, boundary, previousEnd);
            if (start < previousEnd && !IsWhiteSpace(text, start, previousEnd))
            {
                return start;
            }
        }

        var space = FindFirstWhiteSpace(text, minimum + 1, previousEnd);
        if (space > 0)
        {
            var start = SkipWhiteSpace(text, space, previousEnd);
            if (start < previousEnd && !IsWhiteSpace(text, start, previousEnd))
            {
                return start;
            }
        }

        var fallback = minimum;
        if (fallback < previousEnd && char.IsLowSurrogate(text[fallback]) && char.IsHighSurrogate(text[fallback - 1]))
        {
            fallback++;
        }

        return fallback < previousEnd ? fallback : -1;
    }

    /// <summary>Returns the end of the first sentence ending in <c>[from, to)</c>, or -1.</summary>
    private static int FindFirstSentenceBoundary(string text, int from, int to)
    {
        for (var position = from; position < to; position++)
        {
            if (IsBoundary(text, position))
            {
                return position;
            }
        }

        return -1;
    }

    /// <summary>Returns the end of the last sentence ending in <c>[from, to]</c>, or -1.</summary>
    private static int FindLastSentenceBoundary(string text, int from, int to)
    {
        for (var position = to; position >= from; position--)
        {
            if (position <= text.Length && IsBoundary(text, position))
            {
                return position;
            }
        }

        return -1;
    }

    /// <summary><paramref name="position"/> is the exclusive end of a candidate piece.</summary>
    private static bool IsBoundary(string text, int position)
    {
        if (position <= 0 || position > text.Length)
        {
            return false;
        }

        var previous = text[position - 1];
        if (previous == '\n')
        {
            return true;
        }

        if (previous is not ('.' or '!' or '?'))
        {
            return false;
        }

        var followedByBreak = position == text.Length || char.IsWhiteSpace(text[position]) || text[position] is '"' or '\'' or ')' or ']';
        if (!followedByBreak)
        {
            return false;
        }

        if (previous == '.')
        {
            // 12.5 is a number, not a sentence end.
            if (position >= 2 && char.IsDigit(text[position - 2]) && position < text.Length && char.IsDigit(text[position]))
            {
                return false;
            }

            var wordStart = position - 1;
            while (wordStart > 0 && (char.IsLetterOrDigit(text[wordStart - 1]) || text[wordStart - 1] is '.' or '-'))
            {
                wordStart--;
            }

            if (Abbreviations.Contains(text[wordStart..(position - 1)]))
            {
                return false;
            }
        }

        return true;
    }

    private static int FindLastWhiteSpace(string text, int from, int to)
    {
        for (var position = to; position >= from; position--)
        {
            if (char.IsWhiteSpace(text[position - 1]))
            {
                return position - 1;
            }
        }

        return -1;
    }

    private static int FindFirstWhiteSpace(string text, int from, int to)
    {
        for (var position = from; position < to; position++)
        {
            if (char.IsWhiteSpace(text[position]))
            {
                return position;
            }
        }

        return -1;
    }

    private static int SkipWhiteSpace(string text, int position, int end)
    {
        while (position < end && char.IsWhiteSpace(text[position]))
        {
            position++;
        }

        return position;
    }

    private static int TrimEndWhiteSpace(string text, int start, int end)
    {
        while (end > start && char.IsWhiteSpace(text[end - 1]))
        {
            end--;
        }

        return end;
    }

    /// <summary>Moves an exclusive end one position left if it would split a surrogate pair.</summary>
    private static int SnapBeforeSurrogate(string text, int end)
    {
        if (end > 0 && end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
        {
            return end - 1;
        }

        return end;
    }

    private static bool IsWhiteSpace(string text, int start, int end)
    {
        for (var i = start; i < end; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
            {
                return false;
            }
        }

        return true;
    }
}
