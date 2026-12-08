using System.Text.RegularExpressions;
using EnterpriseAIAssistant.Application.DTOs;
using EnterpriseAIAssistant.Application.Interfaces;
using EnterpriseAIAssistant.Infrastructure.Configuration;

namespace EnterpriseAIAssistant.Infrastructure.Retrieval;

/// <summary>
/// Process-local lexical store using BM25 ranking.
/// Data is lost when the application stops.
/// </summary>
public sealed class InMemoryKeywordStore : IKeywordStore
{
    private const double K1 = 1.5;
    private const double B = 0.75;

    private static readonly Regex TokenPattern = new(
        @"[\p{L}\p{N}]+(?:[-_.][\p{L}\p{N}]+)*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly object _gate = new();

    private readonly Dictionary<(string DocumentId, int ChunkIndex), IndexedChunk>
        _chunks = new();

    public Task UpsertAsync(
        IReadOnlyCollection<DocumentChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        cancellationToken.ThrowIfCancellationRequested();

        if (chunks.Count == 0)
        {
            return Task.CompletedTask;
        }

        // Prepare the complete batch before modifying the store.
        var prepared = new Dictionary<
            (string DocumentId, int ChunkIndex), IndexedChunk>();

        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ArgumentNullException.ThrowIfNull(chunk);
            ArgumentException.ThrowIfNullOrWhiteSpace(chunk.DocumentId);
            ArgumentException.ThrowIfNullOrWhiteSpace(chunk.Source);
            ArgumentException.ThrowIfNullOrWhiteSpace(chunk.Content);

            if (chunk.ChunkIndex < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(chunks), "ChunkIndex cannot be negative.");
            }

            var tokens = Tokenize(chunk.Content);

            var frequencies = new Dictionary<string, int>(
                StringComparer.Ordinal);

            foreach (var token in tokens)
            {
                frequencies[token] = frequencies.GetValueOrDefault(token) + 1;
            }

            var indexedChunk = new IndexedChunk(
                chunk,
                frequencies,
                tokens.Length);

            var key = (chunk.DocumentId, chunk.ChunkIndex);
            prepared[key] = indexedChunk;
        }

        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            foreach (var item in prepared)
            {
                _chunks[item.Key] = item.Value;
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<KeywordSearchResult>> SearchAsync(
        string query,
        int topK,
        CancellationToken cancellationToken = default,
        string? sourceFilter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        if (topK is < 1 or > RetrievalLimits.MaximumTopK)
        {
            throw new ArgumentOutOfRangeException(
                nameof(topK),
                $"topK must be between 1 and {RetrievalLimits.MaximumTopK}.");
        }

        if (sourceFilter is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilter);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var queryTerms = Tokenize(query)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (queryTerms.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<KeywordSearchResult>>(
                Array.Empty<KeywordSearchResult>());
        }

        IndexedChunk[] snapshot;

        lock (_gate)
        {
            snapshot = _chunks.Values.ToArray();
        }

        if (snapshot.Length == 0)
        {
            return Task.FromResult<IReadOnlyList<KeywordSearchResult>>(
                Array.Empty<KeywordSearchResult>());
        }

        // BM25 corpus statistics are calculated over the complete index.
        var documentCount = snapshot.Length;

        var averageDocumentLength =
            snapshot.Average(item => item.DocumentLength);

        var documentFrequencies = new Dictionary<string, int>(
            StringComparer.Ordinal);

        foreach (var item in snapshot)
        {
            foreach (var term in item.TermFrequencies.Keys)
            {
                documentFrequencies[term] =
                    documentFrequencies.GetValueOrDefault(term) + 1;
            }
        }

        // Apply source filtering to candidate documents.
        var candidates = snapshot
            .Where(item =>
                sourceFilter is null ||
                string.Equals(
                    item.Chunk.Source,
                    sourceFilter,
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var results = new List<KeywordSearchResult>();

        foreach (var item in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var score = CalculateBm25Score(
                item,
                queryTerms,
                documentCount,
                averageDocumentLength,
                documentFrequencies);

            if (score > 0)
            {
                results.Add(new KeywordSearchResult(item.Chunk, score));
            }
        }

        IReadOnlyList<KeywordSearchResult> rankedResults = results
            .OrderByDescending(item => item.LexicalScore)
            .ThenBy(item => item.Chunk.Source, StringComparer.Ordinal)
            .ThenBy(item => item.Chunk.DocumentId, StringComparer.Ordinal)
            .ThenBy(item => item.Chunk.ChunkIndex)
            .Take(topK)
            .ToArray();

        return Task.FromResult(rankedResults);
    }

    private static double CalculateBm25Score(
        IndexedChunk document,
        IReadOnlyCollection<string> queryTerms,
        int documentCount,
        double averageDocumentLength,
        IReadOnlyDictionary<string, int> documentFrequencies)
    {
        var score = 0d;

        foreach (var term in queryTerms)
        {
            if (!document.TermFrequencies.TryGetValue(
                    term, out var termFrequency))
            {
                continue;
            }

            var documentFrequency = documentFrequencies[term];

            var inverseDocumentFrequency = Math.Log(
                1d +
                (documentCount - documentFrequency + 0.5d) /
                (documentFrequency + 0.5d));

            var lengthNormalization =
                averageDocumentLength > 0
                    ? 1d - B +
                      B * document.DocumentLength / averageDocumentLength
                    : 1d;

            var termScore =
                inverseDocumentFrequency *
                (termFrequency * (K1 + 1d)) /
                (termFrequency + K1 * lengthNormalization);

            score += termScore;
        }

        return score;
    }

    private static string[] Tokenize(string text)
    {
        return TokenPattern
            .Matches(text)
            .Select(match => match.Value.ToLowerInvariant())
            .ToArray();
    }

    private sealed record IndexedChunk(
        DocumentChunk Chunk,
        IReadOnlyDictionary<string, int> TermFrequencies,
        int DocumentLength);
}
