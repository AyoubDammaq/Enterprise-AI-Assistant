namespace EnterpriseAIAssistant.Application.DTOs;

/// <summary>
/// Represents a document chunk returned by lexical search.
/// </summary>
public sealed record KeywordSearchResult(
    DocumentChunk Chunk,
    double LexicalScore);