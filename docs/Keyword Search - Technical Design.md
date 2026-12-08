# Keyword Search: Technical Design

## 1. Objective

Add lexical search to the existing RAG architecture as a complement to Vector Search.

The implementation will remain local, deterministic, testable, and independent of external search engines.

## 2. Search strategy

| Search method | Strength |
|---|---|
| Vector Search | Semantic similarity, synonyms, paraphrases |
| Keyword Search | Exact terms, technical identifiers, error codes |

Keyword Search will use **BM25**.

Initial parameters:
- `k1 = 1.5`
- `b = 0.75`

These are starting values, not optimized parameters.

BM25 considers:
- Term frequency in a document.
- Inverse document frequency across the indexed collection.
- Document length relative to the average document length.

No stemming, synonym expansion, or stop-word removal will be introduced initially.

## 3. Indexed fields

| Field | Usage |
|---|---|
| `Content` | Primary lexical search field |
| `Source` | Provenance and exact source filtering |
| `DocumentId` | Internal document identity |
| `ChunkIndex` | Chunk identity and deterministic ordering |
| `Section` | Excluded for now; not populated by the current loader |
| `Title` | Excluded; not currently available in the model |

Only `Content` contributes to the BM25 score.

`Source` filtering is case-insensitive and exact. BM25 corpus statistics are calculated over the full indexed corpus, while `sourceFilter` restricts candidate chunks before final ranking and TopK selection.

## 4. Token normalization

Initial normalization rules:

1. Convert text to lowercase using invariant casing.
2. Treat repeated whitespace as a single separator.
3. Treat punctuation as a separator, while preserving internal `-`, `_`, and `.` in technical identifiers.
4. Support Unicode letters and digits.
5. Preserve identifiers such as `HTTP-401`, `ERR-401`, `api_key`, and `v1.2`.

No stemming, synonym expansion, or stop-word removal.

## 5. Application contracts

### IKeywordStore

```csharp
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
```

### KeywordSearchResult

```csharp
public sealed record KeywordSearchResult(
    DocumentChunk Chunk,
    double LexicalScore);
```

`LexicalScore` is deliberately separate from `RetrievedChunk.SimilarityScore`, which represents cosine similarity.

## 6. Infrastructure design

Implement `InMemoryKeywordStore` in Infrastructure.

Expected behavior:
- Store chunks using a stable identity based on document ID and chunk index.
- Re-indexing an existing chunk updates it instead of creating a duplicate.
- Search only indexed content.
- Apply `sourceFilter` before ranking.
- Return at most `topK` results.
- Sort by lexical score descending.
- Resolve equal scores deterministically using `Source` ordinal, then `DocumentId` then `ChunkIndex`.
- Return an empty result when no indexed terms match.
- Validate inputs and observe cancellation.
- Calculate BM25 corpus statistics using the full indexed corpus.
- Apply `sourceFilter` to candidate chunks before final ranking and `TopK` selection.

The implementation must not call `IEmbeddingService`.

## 7. Indexing integration and consistency

The indexing pipeline maintains both:
- Vector index through `IVectorStore`.
- Lexical index through `IKeywordStore`.

The current in-memory stores do not provide a shared transaction. Therefore, updating both stores cannot be considered atomic.

For this prototype:
1. Validate and materialize the input chunks.
2. Generate all embeddings before writing either index.
3. Update the vector store first, preserving the existing semantic retrieval behavior.
4. Update the keyword store with the same chunks.
5. Document the possibility of partial index updates if either store fails.
6. Allow re-indexing to repair inconsistencies between the in-memory indexes.

If the keyword store update fails after the vector store has been updated, the two indexes may temporarily become inconsistent. Re-indexing the same chunks can restore consistency.

This limitation must not be presented as production-grade transactional consistency.

## 8. Testing strategy

Tests for `InMemoryKeywordStore`:

- Matching terms return relevant chunks.
- Exact technical identifiers are searchable.
- Search is case-insensitive.
- Punctuation and whitespace normalization work as specified.
- No match returns an empty collection.
- `sourceFilter` selects only the requested source.
- Unknown source returns no results.
- TopK limits the result count.
- Equal scores produce deterministic ordering.
- Invalid queries and TopK values are rejected.
- Cancellation is respected.
- Re-indexing updates an existing chunk without duplication.

Additional integration tests:
- Indexing populates both stores.
- Keyword Search does not invoke `IEmbeddingService`.
- Failure behavior of the two-store update is documented and tested where practical.

## 9. Scope boundaries

Not included in this iteration:
- Elasticsearch or OpenSearch.
- External search infrastructure.
- Synonym dictionaries.
- Stemming and language-specific analyzers.
- Title or section weighting.
- Hybrid ranking or Reciprocal Rank Fusion (RRF).

These can be evaluated in later stages.

## 10. Expected outcome

A standalone lexical search capability that complements the existing Vector Search, preserves the current architecture, and provides a foundation for Hybrid Search in the next stage.