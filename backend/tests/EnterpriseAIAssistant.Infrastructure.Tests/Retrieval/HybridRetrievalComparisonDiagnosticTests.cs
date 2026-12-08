using EnterpriseAIAssistant.Application.DTOs;
using EnterpriseAIAssistant.Application.Interfaces;
using EnterpriseAIAssistant.Infrastructure.Configuration;
using EnterpriseAIAssistant.Infrastructure.Documents;
using EnterpriseAIAssistant.Infrastructure.Retrieval;
using EnterpriseAIAssistant.Infrastructure.Tests.Evaluation;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using Xunit.Abstractions;

namespace EnterpriseAIAssistant.Infrastructure.Tests.Retrieval;

[Trait("Category", "Integration")]
public class HybridRetrievalComparisonDiagnosticTests(ITestOutputHelper output)
{
    [Fact]
    public async Task CompareVectorBm25AndHybridRetrieval()
    {
        // 1. Validate the evaluation corpus path.
        var documentsPath = Environment.GetEnvironmentVariable("RAG_DOCUMENTS_PATH");

        Assert.False(
            string.IsNullOrWhiteSpace(documentsPath),
            "Set the RAG_DOCUMENTS_PATH environment variable.");

        Assert.True(
            Directory.Exists(documentsPath),
            $"Documents directory not found: {documentsPath}");

        const int chunkSize = 800;
        const int chunkOverlap = 100;
        const int topK = 5;
        const int candidateTopK = 20;
        const int rrfConstant = 60;
        const double minimumSimilarityScore = 0.50;

        // 2. Load the corpus once, using the same chunking configuration.
        var loader = new FileSystemDocumentLoader(
            Options.Create(new DocumentLoadingOptions
            {
                RootDirectory = documentsPath!,
                ChunkSize = chunkSize,
                ChunkOverlap = chunkOverlap
            }));

        var loadedChunks = await loader.LoadAsync(documentsPath!);

        Assert.NotEmpty(loadedChunks);

        var knowledgeChunks = loadedChunks
            .Where(chunk =>
                !string.Equals(
                    Path.GetFileName(chunk.Source),
                    "evaluation-questions.md",
                    StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.NotEmpty(knowledgeChunks);

        var documentCount = knowledgeChunks
            .Select(chunk => Path.GetFileName(chunk.Source))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        Assert.Equal(3, documentCount);

        // 3. Verify that every annotated relevant chunk exists in the corpus.
        var expectedChunkIds = RetrievalEvaluationDataset.PositiveCases
            .SelectMany(evaluationCase => evaluationCase.RelevantChunkIds)
            .ToHashSet(StringComparer.Ordinal);

        var actualChunkIds = knowledgeChunks
            .Select(chunk => chunk.ChunkId)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var expectedChunkId in expectedChunkIds)
        {
            Assert.Contains(expectedChunkId, actualChunkIds);
        }

        output.WriteLine("=== Corpus ===");
        output.WriteLine($"Documents: {documentCount}");
        output.WriteLine($"Chunks: {knowledgeChunks.Length}");
        output.WriteLine($"Annotated relevant chunks: {expectedChunkIds.Count}");
        output.WriteLine($"Chunk size: {chunkSize}");
        output.WriteLine($"Chunk overlap: {chunkOverlap}");
        output.WriteLine("");

        // 4. Configure Ollama embeddings and initialize both stores.
        using var httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60)
        };

        IEmbeddingService embeddingService = new OllamaEmbeddingService(
            httpClient,
            Options.Create(new OllamaEmbeddingOptions()));

        var retrievalOptions = Options.Create(new RetrievalOptions
        {
            TopK = topK,
            MinimumSimilarityScore = minimumSimilarityScore
        });

        IVectorStore vectorStore = new InMemoryVectorStore(
            NullLogger<InMemoryVectorStore>.Instance,
            retrievalOptions);

        var keywordStore = new InMemoryKeywordStore();

        // 5. Index exactly the same chunks into both stores.
        var indexer = new KnowledgeIndexer(
            embeddingService,
            vectorStore,
            keywordStore);

        var indexedCount = await indexer.IndexAsync(knowledgeChunks);

        Assert.Equal(knowledgeChunks.Length, indexedCount);

        output.WriteLine("=== Indexing ===");
        output.WriteLine($"Chunks indexed: {indexedCount}");
        output.WriteLine("");

        // 6. Initialize the three retrieval strategies.
        IVectorRetriever vectorRetriever = new KnowledgeRetriever(
            embeddingService,
            vectorStore,
            retrievalOptions);

        var hybridRetriever = new HybridKnowledgeRetriever(
            vectorRetriever,
            keywordStore,
            retrievalOptions,
            Options.Create(new HybridRetrievalOptions
            {
                CandidateTopK = candidateTopK,
                RrfConstant = rrfConstant
            }));

        var strategies = new (
            string Name,
            Func<string, Task<IReadOnlyList<DocumentChunk>>> Search)[]
        {
            (
                "Vector",
                async question =>
                {
                    var results = await vectorRetriever.SearchAsync(
                        question,
                        topK: topK);

                    return results
                        .Select(result => result.Chunk)
                        .ToArray();
                }
            ),
            (
                "BM25",
                async question =>
                {
                    var results = await keywordStore.SearchAsync(
                        question,
                        topK);

                    return results
                        .Select(result => result.Chunk)
                        .ToArray();
                }
            ),
            (
                "Hybrid",
                async question =>
                {
                    var results = await hybridRetriever.SearchAsync(
                        question,
                        topK: topK);

                    return results
                        .Select(result => result.Chunk)
                        .ToArray();
                }
            )
        };

        // 7. Prepare the ground-truth annotations.
        IReadOnlyList<IReadOnlySet<string>> relevantChunkIds =
            RetrievalEvaluationDataset.PositiveCases
                .Select(evaluationCase => evaluationCase.RelevantChunkIds)
                .ToArray();

        output.WriteLine("========================================");
        output.WriteLine(" COMPARATIVE RETRIEVAL EVALUATION");
        output.WriteLine("========================================");
        output.WriteLine($"Positive questions: {RetrievalEvaluationDataset.PositiveCases.Count}");
        output.WriteLine($"Negative questions: {RetrievalEvaluationDataset.NegativeQuestions.Count}");
        output.WriteLine($"Candidate TopK: {candidateTopK}");
        output.WriteLine($"RRF constant: {rrfConstant}");
        output.WriteLine("");

        // 8. Evaluate each strategy independently.
        foreach (var strategy in strategies)
        {
            output.WriteLine("----------------------------------------");
            output.WriteLine($"STRATEGY: {strategy.Name}");
            output.WriteLine("----------------------------------------");

            var retrievedIdsByPositiveQuery =
                new List<IReadOnlyList<string>>();

            // Positive queries: calculate ranking metrics.
            for (var i = 0;
                 i < RetrievalEvaluationDataset.PositiveCases.Count;
                 i++)
            {
                var evaluationCase =
                    RetrievalEvaluationDataset.PositiveCases[i];

                var results = await strategy.Search(evaluationCase.Question);

                var retrievedIds = results
                    .Select(chunk => chunk.ChunkId)
                    .ToArray();

                retrievedIdsByPositiveQuery.Add(retrievedIds);

                output.WriteLine(
                    $"Q{i + 1}: {evaluationCase.Question}");

                if (results.Count == 0)
                {
                    output.WriteLine("  No chunks retrieved.");
                }
                else
                {
                    for (var rank = 0; rank < results.Count; rank++)
                    {
                        var chunk = results[rank];

                        var isRelevant = evaluationCase.RelevantChunkIds
                            .Contains(chunk.ChunkId);

                        output.WriteLine(
                            $"  #{rank + 1} | {chunk.ChunkId} | Matches annotation: {isRelevant}");
                    }
                }
            }

            // Calculate metrics at K=3 and K=5.
            var metricsAt3 = RetrievalMetricsCalculator.Calculate(
                retrievedIdsByPositiveQuery,
                relevantChunkIds,
                k: 3);

            var metricsAt5 = RetrievalMetricsCalculator.Calculate(
                retrievedIdsByPositiveQuery,
                relevantChunkIds,
                k: 5);

            output.WriteLine("");
            output.WriteLine("Metrics:");
            output.WriteLine(
                $"P@3={metricsAt3.PrecisionAtK:F3} | " +
                $"R@3={metricsAt3.RecallAtK:F3} | " +
                $"HitRate@3={metricsAt3.HitRateAtK:F3} | " +
                $"MRR={metricsAt3.MeanReciprocalRank:F3}");

            output.WriteLine(
                $"P@5={metricsAt5.PrecisionAtK:F3} | " +
                $"R@5={metricsAt5.RecallAtK:F3} | " +
                $"HitRate@5={metricsAt5.HitRateAtK:F3} | " +
                $"MRR={metricsAt5.MeanReciprocalRank:F3}");

            // Negative queries: report retrieval behavior separately.
            // Retrieved chunks are not automatically false positives.
            var negativeQueriesWithResults = 0;
            var negativeQueriesWithoutResults = 0;

            output.WriteLine("");
            output.WriteLine("Negative queries:");

            foreach (var negativeQuestion in RetrievalEvaluationDataset.NegativeQuestions)
            {
                var results = await strategy.Search(negativeQuestion);

                if (results.Count > 0)
                {
                    negativeQueriesWithResults++;
                }
                else
                {
                    negativeQueriesWithoutResults++;
                }

                output.WriteLine(
                    $"  {negativeQuestion} | Retrieved chunks: {results.Count}");
            }

            output.WriteLine(
                $"Negative queries with results: {negativeQueriesWithResults}");

            output.WriteLine(
                $"Negative queries without results: {negativeQueriesWithoutResults}");

            output.WriteLine(
                "Note: Retrieved chunks for negative questions require manual relevance review.");

            output.WriteLine("");
        }

        output.WriteLine("=== Comparative evaluation completed ===");
    }
}
