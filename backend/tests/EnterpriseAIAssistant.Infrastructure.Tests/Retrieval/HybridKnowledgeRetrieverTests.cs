using EnterpriseAIAssistant.Application.DTOs;
using EnterpriseAIAssistant.Application.Interfaces;
using EnterpriseAIAssistant.Infrastructure.Configuration;
using EnterpriseAIAssistant.Infrastructure.Retrieval;
using Microsoft.Extensions.Options;
using Moq;

namespace EnterpriseAIAssistant.Infrastructure.Tests.Retrieval;

public sealed class HybridKnowledgeRetrieverTests
{
    private const int RrfConstant = 60;
    private const int CandidateTopK = 20;

    private static HybridKnowledgeRetriever CreateRetriever(
        Mock<IVectorRetriever> vectorRetriever,
        Mock<IKeywordStore> keywordStore,
        int candidateTopK = CandidateTopK,
        int rrfConstant = RrfConstant,
        int configuredTopK = 5)
    {
        return new HybridKnowledgeRetriever(
            vectorRetriever.Object,
            keywordStore.Object,
            Options.Create(new RetrievalOptions { TopK = configuredTopK }),
            Options.Create(new HybridRetrievalOptions
            {
                CandidateTopK = candidateTopK,
                RrfConstant = rrfConstant
            }));
    }

    private static DocumentChunk Chunk(
        string documentId,
        string source,
        int chunkIndex,
        string content)
    {
        return new DocumentChunk(
            documentId,
            source,
            chunkIndex,
            content);
    }

    private static Mock<IVectorRetriever> CreateVectorMock(
        params RetrievedChunk[] results)
    {
        var mock = new Mock<IVectorRetriever>();

        mock.Setup(service => service.SearchAsync(
                It.IsAny<string>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((IReadOnlyList<RetrievedChunk>)results);

        return mock;
    }

    private static Mock<IKeywordStore> CreateKeywordMock(
        params KeywordSearchResult[] results)
    {
        var mock = new Mock<IKeywordStore>();

        mock.Setup(service => service.SearchAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ReturnsAsync((IReadOnlyList<KeywordSearchResult>)results);

        return mock;
    }

    [Fact]
    public async Task SearchAsync_FusesVectorAndKeywordRanks_UsingRrf()
    {
        // Arrange
        var chunkA = Chunk("doc-a", "a.md", 0, "Vector result A");
        var chunkB = Chunk("doc-b", "b.md", 0, "Shared result B");
        var chunkC = Chunk("doc-c", "c.md", 0, "Keyword result C");

        var vector = CreateVectorMock(
            new RetrievedChunk(chunkA, 0.95),
            new RetrievedChunk(chunkB, 0.85));

        var keyword = CreateKeywordMock(
            new KeywordSearchResult(chunkB, 12.5),
            new KeywordSearchResult(chunkC, 10.2));

        var retriever = CreateRetriever(vector, keyword);

        // Act
        var results = await retriever.SearchAsync("test query");

        // Assert
        Assert.Equal(3, results.Count);

        // B appears at rank 2 in vector search and rank 1 in keyword search.
        var expectedBScore =
            (1d / (RrfConstant + 2)) +
            (1d / (RrfConstant + 1));

        Assert.Equal("doc-b", results[0].Chunk.DocumentId);
        Assert.Equal(expectedBScore, results[0].RelevanceScore, 10);

        // A appears at rank 1 in vector search.
        Assert.Equal("doc-a", results[1].Chunk.DocumentId);
        Assert.Equal(1d / (RrfConstant + 1), results[1].RelevanceScore, 10);

        // C appears at rank 2 in keyword search.
        Assert.Equal("doc-c", results[2].Chunk.DocumentId);
        Assert.Equal(1d / (RrfConstant + 2), results[2].RelevanceScore, 10);
    }

    [Fact]
    public async Task SearchAsync_DuplicateChunk_PreservesVectorPayload()
    {
        // Arrange
        var vectorChunk = Chunk(
            "doc-1",
            "vector-source.md",
            0,
            "Vector payload");

        var keywordChunk = Chunk(
            "doc-1",
            "keyword-source.md",
            0,
            "Keyword payload");

        var vector = CreateVectorMock(
            new RetrievedChunk(vectorChunk, 0.95));

        var keyword = CreateKeywordMock(
            new KeywordSearchResult(keywordChunk, 10));

        var retriever = CreateRetriever(vector, keyword);

        // Act
        var results = await retriever.SearchAsync("test query");

        // Assert
        var result = Assert.Single(results);

        Assert.Equal("vector-source.md", result.Chunk.Source);
        Assert.Equal("Vector payload", result.Chunk.Content);

        var expectedScore = 2d / (RrfConstant + 1);
        Assert.Equal(expectedScore, result.RelevanceScore, 10);
    }

    [Fact]
    public async Task SearchAsync_IncludesChunksReturnedByOnlyOneEngine()
    {
        // Arrange
        var vectorChunk = Chunk("vector-doc", "vector.md", 0, "Vector only");
        var keywordChunk = Chunk("keyword-doc", "keyword.md", 0, "Keyword only");

        var vector = CreateVectorMock(
            new RetrievedChunk(vectorChunk, 0.90));

        var keyword = CreateKeywordMock(
            new KeywordSearchResult(keywordChunk, 8));

        var retriever = CreateRetriever(vector, keyword);

        // Act
        var results = await retriever.SearchAsync("test query");

        // Assert
        Assert.Equal(2, results.Count);

        Assert.Contains(results, result =>
            result.Chunk.DocumentId == "vector-doc");

        Assert.Contains(results, result =>
            result.Chunk.DocumentId == "keyword-doc");
    }

    [Fact]
    public async Task SearchAsync_RespectsFinalTopK()
    {
        // Arrange
        var vector = CreateVectorMock(
            new RetrievedChunk(Chunk("doc-a", "a.md", 0, "A"), 0.95),
            new RetrievedChunk(Chunk("doc-b", "b.md", 0, "B"), 0.90));

        var keyword = CreateKeywordMock(
            new KeywordSearchResult(
                Chunk("doc-c", "c.md", 0, "C"), 10));

        var retriever = CreateRetriever(
            vector,
            keyword,
            configuredTopK: 5);

        // Act
        var results = await retriever.SearchAsync("test query", topK: 2);

        // Assert
        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task SearchAsync_ForwardsCandidateTopKAndSourceFilter()
    {
        // Arrange
        const string query = "password recovery";
        const string sourceFilter = "support.md";

        var vector = CreateVectorMock();
        var keyword = CreateKeywordMock();

        var retriever = CreateRetriever(
            vector,
            keyword,
            candidateTopK: 15);

        // Act
        await retriever.SearchAsync(
            query,
            sourceFilter: sourceFilter);

        // Assert
        vector.Verify(service => service.SearchAsync(
                query,
                15,
                It.IsAny<CancellationToken>(),
                sourceFilter),
            Times.Once);

        keyword.Verify(service => service.SearchAsync(
                query,
                15,
                It.IsAny<CancellationToken>(),
                sourceFilter),
            Times.Once);
    }

    [Fact]
    public async Task SearchAsync_WhenVectorEngineFails_PropagatesException()
    {
        // Arrange
        var vector = new Mock<IVectorRetriever>();
        var keyword = CreateKeywordMock();

        vector.Setup(service => service.SearchAsync(
                It.IsAny<string>(),
                It.IsAny<int?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ThrowsAsync(new InvalidOperationException("Vector engine failed."));

        var retriever = CreateRetriever(vector, keyword);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => retriever.SearchAsync("test query"));
    }

    [Fact]
    public async Task SearchAsync_WhenKeywordEngineFails_PropagatesException()
    {
        // Arrange
        var vector = CreateVectorMock();
        var keyword = new Mock<IKeywordStore>();

        keyword.Setup(service => service.SearchAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<string?>()))
            .ThrowsAsync(new InvalidOperationException("Keyword engine failed."));

        var retriever = CreateRetriever(vector, keyword);

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => retriever.SearchAsync("test query"));
    }

    [Fact]
    public async Task SearchAsync_ForwardsCancellationTokenToBothEngines()
    {
        // Arrange
        using var cts = new CancellationTokenSource();

        var vector = CreateVectorMock();
        var keyword = CreateKeywordMock();

        var retriever = CreateRetriever(vector, keyword);

        // Act
        await retriever.SearchAsync(
            "test query",
            cancellationToken: cts.Token);

        // Assert
        vector.Verify(service => service.SearchAsync(
                It.IsAny<string>(),
                It.IsAny<int?>(),
                cts.Token,
                It.IsAny<string?>()),
            Times.Once);

        keyword.Verify(service => service.SearchAsync(
                It.IsAny<string>(),
                It.IsAny<int>(),
                cts.Token,
                It.IsAny<string?>()),
            Times.Once);
    }
}
