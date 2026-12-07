using EnterpriseAIAssistant.Application.DTOs;

namespace EnterpriseAIAssistant.Application.Interfaces;

/// <summary>
/// Retrieves document chunks using vector similarity search.
/// </summary>
public interface IVectorRetriever
{
    Task<IReadOnlyList<RetrievedChunk>> SearchAsync(
        string query,
        int? topK = null,
        CancellationToken cancellationToken = default,
        string? sourceFilter = null);
}
