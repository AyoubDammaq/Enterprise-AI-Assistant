namespace EnterpriseAIAssistant.Infrastructure.Configuration;

/// <summary>
/// Configuration options for hybrid retrieval.
/// </summary>
public sealed class HybridRetrievalOptions
{
    public const string SectionName = "HybridRetrieval";

    /// <summary>
    /// Maximum number of candidates retrieved by each search engine.
    /// </summary>
    public int CandidateTopK { get; set; } = 20;

    /// <summary>
    /// Reciprocal Rank Fusion constant.
    /// </summary>
    public int RrfConstant { get; set; } = 60;
}
