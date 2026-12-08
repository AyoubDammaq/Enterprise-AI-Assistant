using EnterpriseAIAssistant.Application.DTOs;
using EnterpriseAIAssistant.Infrastructure.Configuration;
using EnterpriseAIAssistant.Infrastructure.Retrieval;

namespace EnterpriseAIAssistant.Infrastructure.Tests.Retrieval;

public sealed class InMemoryKeywordStoreTests
{
    [Fact]
    public async Task SearchAsync_WhenTermMatches_ReturnsMatchingChunk()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "support-faq.md", 0, "How to reset your password?")
        ]);

        var results = await store.SearchAsync("password", topK: 5);

        var result = Assert.Single(results);
        Assert.Equal("support-faq.md", result.Chunk.Source);
        Assert.True(result.LexicalScore > 0);
    }

    [Fact]
    public async Task SearchAsync_IsCaseInsensitive()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "support-faq.md", 0, "PASSWORD RESET PROCEDURE")
        ]);

        var results = await store.SearchAsync("password reset", topK: 5);

        Assert.Single(results);
    }

    [Theory]
    [InlineData("HTTP-401")]
    [InlineData("api_key")]
    [InlineData("v1.2")]
    public async Task SearchAsync_PreservesTechnicalIdentifiers(string identifier)
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("technical-doc", "technical.md", 0,
                $"The system returns {identifier} when authentication fails.")
        ]);

        var results = await store.SearchAsync(identifier, topK: 5);

        var result = Assert.Single(results);
        Assert.True(result.LexicalScore > 0);
    }

    [Fact]
    public async Task SearchAsync_PunctuationActsAsSeparator()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "faq.md", 0, "Password, reset; account access.")
        ]);

        var results = await store.SearchAsync("password reset", topK: 5);

        Assert.Single(results);
    }

    [Fact]
    public async Task SearchAsync_WhenNoTermMatches_ReturnsEmptyResults()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "faq.md", 0, "How to reset your password?")
        ]);

        var results = await store.SearchAsync("billing invoice", topK: 5);

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_WhenCorpusIsEmpty_ReturnsEmptyResults()
    {
        var store = new InMemoryKeywordStore();

        var results = await store.SearchAsync("password", topK: 5);

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_PunctuationOnlyQuery_ReturnsEmptyResults()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "faq.md", 0, "Password reset procedure.")
        ]);

        var results = await store.SearchAsync("!!! ??? ...", topK: 5);

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_RanksMoreRelevantChunksFirst()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("doc-1", "a.md", 0, "password password reset procedure"),
            Chunk("doc-2", "b.md", 0, "password reset procedure")
        ]);

        var results = await store.SearchAsync("password", topK: 5);

        Assert.Equal(2, results.Count);
        Assert.True(results[0].LexicalScore > results[1].LexicalScore);
    }

    [Fact]
    public async Task SearchAsync_RespectsTopK()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("doc-1", "a.md", 0, "password reset"),
            Chunk("doc-2", "b.md", 0, "password recovery"),
            Chunk("doc-3", "c.md", 0, "password account")
        ]);

        var results = await store.SearchAsync("password", topK: 2);

        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task SearchAsync_WithSourceFilter_ReturnsOnlyMatchingSource()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "support-faq.md", 0, "Password reset"),
            Chunk("guide", "product-guide.md", 0, "Password management")
        ]);

        var results = await store.SearchAsync(
            "password",
            topK: 5,
            sourceFilter: "support-faq.md");

        var result = Assert.Single(results);
        Assert.Equal("support-faq.md", result.Chunk.Source);
    }

    [Fact]
    public async Task SearchAsync_WithSourceFilter_IsCaseInsensitive()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "support-faq.md", 0, "Password reset")
        ]);

        var results = await store.SearchAsync(
            "password",
            topK: 5,
            sourceFilter: "SUPPORT-FAQ.MD");

        Assert.Single(results);
    }

    [Fact]
    public async Task SearchAsync_WithUnknownSourceFilter_ReturnsEmptyResults()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("faq", "support-faq.md", 0, "Password reset")
        ]);

        var results = await store.SearchAsync(
            "password",
            topK: 5,
            sourceFilter: "unknown.md");

        Assert.Empty(results);
    }

    [Fact]
    public async Task SearchAsync_AppliesSourceFilterBeforeTopK()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("doc-1", "a.md", 0, "password password reset"),
            Chunk("doc-2", "b.md", 0, "password password recovery"),
            Chunk("faq", "support-faq.md", 0, "password reset")
        ]);

        var results = await store.SearchAsync(
            "password",
            topK: 1,
            sourceFilter: "support-faq.md");

        var result = Assert.Single(results);
        Assert.Equal("support-faq.md", result.Chunk.Source);
    }

    [Fact]
    public async Task SearchAsync_WhenScoresAreEqual_UsesDeterministicOrdering()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("doc-b", "b.md", 0, "password reset"),
            Chunk("doc-a", "a.md", 0, "password reset")
        ]);

        var results = await store.SearchAsync("password", topK: 5);

        Assert.Equal(2, results.Count);
        Assert.Equal("a.md", results[0].Chunk.Source);
        Assert.Equal("b.md", results[1].Chunk.Source);
    }

    [Fact]
    public async Task UpsertAsync_WhenSameKeyExists_ReplacesExistingChunk()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("guide", "guide.md", 0, "old content")
        ]);

        await store.UpsertAsync(
        [
            Chunk("guide", "guide.md", 0, "updated password content")
        ]);

        var results = await store.SearchAsync("password", topK: 5);

        var result = Assert.Single(results);
        Assert.Equal("updated password content", result.Chunk.Content);
    }

    [Fact]
    public async Task UpsertAsync_WithEmptyBatch_DoesNotFail()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(Array.Empty<DocumentChunk>());

        var results = await store.SearchAsync("password", topK: 5);

        Assert.Empty(results);
    }

    [Fact]
    public async Task UpsertAsync_WithInvalidChunk_DoesNotPartiallyModifyStore()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("existing", "existing.md", 0, "original content")
        ]);

        var invalidBatch = new[]
        {
            Chunk("existing", "existing.md", 0, "modified password"),
            Chunk("invalid", "", 0, "invalid source")
        };

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.UpsertAsync(invalidBatch));

        var results = await store.SearchAsync("original", topK: 5);

        var result = Assert.Single(results);
        Assert.Equal("original content", result.Chunk.Content);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task SearchAsync_WithEmptyQuery_Throws(string query)
    {
        var store = new InMemoryKeywordStore();

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.SearchAsync(query, topK: 5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    public async Task SearchAsync_WithInvalidTopK_Throws(int topK)
    {
        var store = new InMemoryKeywordStore();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => store.SearchAsync("password", topK));
    }

    [Fact]
    public async Task SearchAsync_WithMaximumTopK_IsAccepted()
    {
        var store = new InMemoryKeywordStore();

        var chunks = Enumerable.Range(0, RetrievalLimits.MaximumTopK)
            .Select(index => Chunk(
                $"doc-{index}",
                $"doc-{index}.md",
                0,
                "password reset procedure"))
            .ToArray();

        await store.UpsertAsync(chunks);

        var results = await store.SearchAsync(
            "password",
            topK: RetrievalLimits.MaximumTopK);

        Assert.Equal(RetrievalLimits.MaximumTopK, results.Count);
    }

    [Fact]
    public async Task SearchAsync_WithEmptySourceFilter_Throws()
    {
        var store = new InMemoryKeywordStore();

        await Assert.ThrowsAsync<ArgumentException>(
            () => store.SearchAsync(
                "password",
                topK: 5,
                sourceFilter: " "));
    }

    [Fact]
    public async Task SearchAsync_WithCancelledToken_Throws()
    {
        var store = new InMemoryKeywordStore();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.SearchAsync(
                "password",
                topK: 5,
                cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task UpsertAsync_WithCancelledToken_Throws()
    {
        var store = new InMemoryKeywordStore();

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => store.UpsertAsync(
                [Chunk("doc", "doc.md", 0, "password reset")],
                cancellation.Token));
    }

    [Fact]
    public async Task SearchAsync_WhenSourceAndChunkIndexAreEqual_UsesDocumentIdForOrdering()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("doc-b", "guide.md", 0, "password reset"),
        Chunk("doc-a", "guide.md", 0, "password reset")
        ]);

        var results = await store.SearchAsync("password", topK: 5);

        Assert.Equal(2, results.Count);
        Assert.Equal("doc-a", results[0].Chunk.DocumentId);
        Assert.Equal("doc-b", results[1].Chunk.DocumentId);
    }

    [Fact]
    public async Task UpsertAsync_WhenBatchContainsDuplicateKeys_LastChunkWins()
    {
        var store = new InMemoryKeywordStore();

        await store.UpsertAsync(
        [
            Chunk("guide", "guide.md", 0, "old password content"),
        Chunk("guide", "guide.md", 0, "new password content")
        ]);

        var results = await store.SearchAsync("password", topK: 5);

        var result = Assert.Single(results);
        Assert.Equal("new password content", result.Chunk.Content);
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
}
