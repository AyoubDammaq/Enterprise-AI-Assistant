using EnterpriseAIAssistant.Application.DTOs;
using EnterpriseAIAssistant.Application.Interfaces;

namespace EnterpriseAIAssistant.Infrastructure.Retrieval;

public sealed class KnowledgeIndexer(IEmbeddingService embeddingService, IVectorStore vectorStore, IKeywordStore keywordStore) : IKnowledgeIndexer
{
    private readonly IEmbeddingService _embeddingService =
        embeddingService ?? throw new ArgumentNullException(nameof(embeddingService));

    private readonly IVectorStore _vectorStore =
        vectorStore ?? throw new ArgumentNullException(nameof(vectorStore));

    private readonly IKeywordStore _keywordStore =
        keywordStore ?? throw new ArgumentNullException(nameof(keywordStore));

    public async Task<int> IndexAsync(
        IEnumerable<DocumentChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        cancellationToken.ThrowIfCancellationRequested();

        var materialized = chunks.ToArray();
        if (materialized.Length == 0)
        {
            return 0;
        }

        var embeddedChunks = new List<EmbeddedChunk>(materialized.Length);
        foreach (var chunk in materialized)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(chunk);
            ArgumentException.ThrowIfNullOrWhiteSpace(chunk.Content);

            var embedding = await _embeddingService.GenerateEmbeddingAsync(
                chunk.Content, cancellationToken);

            embeddedChunks.Add(new EmbeddedChunk(chunk, embedding));
        }

        // One upsert after embeddings are prepared avoids partially writing a batch on an
        // embedding-provider failure. The store validates dimensions before mutating state.
        // Store semantic embeddings first to preserve the existing RAG behavior.
        await _vectorStore.UpsertAsync(embeddedChunks, cancellationToken);

        // Then index the same chunks for lexical search.
        await _keywordStore.UpsertAsync(materialized, cancellationToken);

        return embeddedChunks.Count;
    }
}
