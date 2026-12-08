using EnterpriseAIAssistant.Application.DTOs;
using EnterpriseAIAssistant.Application.Interfaces;
using EnterpriseAIAssistant.Infrastructure.Configuration;
using Microsoft.Extensions.Options;

namespace EnterpriseAIAssistant.Infrastructure.Retrieval;

/// <summary>
/// Combines vector and lexical retrieval using Reciprocal Rank Fusion.
/// </summary>
public sealed class HybridKnowledgeRetriever(
    IVectorRetriever vectorRetriever,
    IKeywordStore keywordStore,
    IOptions<RetrievalOptions> retrievalOptions,
    IOptions<HybridRetrievalOptions> hybridOptions) : IKnowledgeRetriever
{
    private readonly IVectorRetriever _vectorRetriever = vectorRetriever;
    private readonly IKeywordStore _keywordStore = keywordStore;
    private readonly RetrievalOptions _retrievalOptions = retrievalOptions.Value;
    private readonly HybridRetrievalOptions _hybridOptions = hybridOptions.Value;

    public async Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        string query,
        int? topK = null,
        CancellationToken cancellationToken = default,
        string? sourceFilter = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);

        if (sourceFilter is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourceFilter);
        }

        var effectiveTopK = topK ?? _retrievalOptions.TopK;

        if (effectiveTopK is < 1 or > RetrievalLimits.MaximumTopK)
        {
            throw new ArgumentOutOfRangeException(
                nameof(topK),
                $"topK must be between 1 and {RetrievalLimits.MaximumTopK}.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        var candidateTopK = _hybridOptions.CandidateTopK;

        // Start both retrieval engines before awaiting either one.
        var vectorTask = _vectorRetriever.SearchAsync(
            query,
            candidateTopK,
            cancellationToken,
            sourceFilter);

        var keywordTask = _keywordStore.SearchAsync(
            query,
            candidateTopK,
            cancellationToken,
            sourceFilter);

        // Strict policy: if either engine fails, the hybrid search fails.
        await Task.WhenAll(vectorTask, keywordTask);

        cancellationToken.ThrowIfCancellationRequested();

        var vectorResults = await vectorTask;
        var keywordResults = await keywordTask;

        var fusedResults = new Dictionary<
            (string DocumentId, int ChunkIndex), FusionEntry>();

        // Add vector contributions.
        AddContributions(
            vectorResults.Select(result => result.Chunk).ToArray(),
            fusedResults,
            isVectorResult: true);

        // Add lexical contributions.
        AddContributions(
            keywordResults.Select(result => result.Chunk).ToArray(),
            fusedResults,
            isVectorResult: false);

        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<RetrievedChunk> results = fusedResults.Values
            .OrderByDescending(entry => entry.RelevanceScore)
            .ThenBy(entry => entry.Chunk.Source, StringComparer.Ordinal)
            .ThenBy(entry => entry.Chunk.DocumentId, StringComparer.Ordinal)
            .ThenBy(entry => entry.Chunk.ChunkIndex)
            .Take(effectiveTopK)
            .Select(entry => new RetrievedChunk(
                entry.Chunk,
                entry.RelevanceScore))
            .ToArray();

        return results;
    }

    private void AddContributions(
        IReadOnlyList<DocumentChunk> chunks,
        IDictionary<(string DocumentId, int ChunkIndex), FusionEntry> results,
        bool isVectorResult)
    {
        var seenInCurrentEngine = new HashSet<
            (string DocumentId, int ChunkIndex)>();

        for (var index = 0; index < chunks.Count; index++)
        {
            var chunk = chunks[index];
            var key = (chunk.DocumentId, chunk.ChunkIndex);

            // Avoid counting the same chunk twice within one engine.
            if (!seenInCurrentEngine.Add(key))
            {
                continue;
            }

            var rank = index + 1;
            var contribution = 1d / (_hybridOptions.RrfConstant + rank);

            if (!results.TryGetValue(key, out var entry))
            {
                entry = new FusionEntry(chunk);
                results.Add(key, entry);
            }

            // The vector payload is canonical when both engines return
            // the same chunk.
            if (isVectorResult)
            {
                entry.Chunk = chunk;
            }

            entry.RelevanceScore += contribution;
        }
    }

    private sealed class FusionEntry(DocumentChunk chunk)
    {
        public DocumentChunk Chunk { get; set; } = chunk;

        public double RelevanceScore { get; set; }
    }
}
