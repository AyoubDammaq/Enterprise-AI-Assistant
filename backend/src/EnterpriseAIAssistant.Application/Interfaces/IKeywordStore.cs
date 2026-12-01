using EnterpriseAIAssistant.Application.DTOs;

namespace EnterpriseAIAssistant.Application.Interfaces;

/// <summary>
/// Stores document chunks and searches them using lexical relevance.
/// </summary>
public interface IKeywordStore
{
    Task UpsertAsync(
        IReadOnlyCollection<DocumentChunk> chunks,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<KeywordSearchResult>> SearchAsync(
        string query,
        int topK,
        CancellationToken cancellationToken = default,
        string? sourceFilter = null);
}