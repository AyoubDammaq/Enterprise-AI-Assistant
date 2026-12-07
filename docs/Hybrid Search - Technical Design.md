
# Hybrid Search — Technical Design

## 1. Objective

Implement Hybrid Search by combining:

- **Vector Search:** semantic similarity using embeddings and cosine similarity.
- **Keyword Search:** lexical relevance using BM25.
- **Reciprocal Rank Fusion (RRF):** merge and rank the results from both engines.

The goal is to improve retrieval coverage while preserving the existing RAG pipeline contract.

## 2. Current Architecture

The current architecture contains:

- `IVectorStore`: stores and searches vector embeddings.
- `IKeywordStore`: stores and searches document chunks using BM25.
- `IKnowledgeRetriever`: exposes retrieval to the RAG application.
- `KnowledgeRetriever`: currently implements `IKnowledgeRetriever` and performs vector retrieval.
- `KnowledgeIndexer`: indexes chunks in both stores.

`RagService` consumes `IKnowledgeRetriever` and returns retrieved context to the AI service.

## 3. Proposed Architecture

Introduce a dedicated `IVectorRetriever` abstraction.

`KnowledgeRetriever` will implement `IVectorRetriever` and remain responsible exclusively for vector retrieval.

A new `HybridKnowledgeRetriever` will implement `IKnowledgeRetriever` and orchestrate both retrieval engines.

### Architecture flow

RagService→ IKnowledgeRetriever→ HybridKnowledgeRetriever→ Parallel retrieval:

- IVectorRetriever → KnowledgeRetriever → IVectorStore
- IKeywordStore → BM25
  → RRF Fusion
  → RetrievedChunk results

This avoids circular dependencies and keeps `RagService` independent of the retrieval strategy.

## 4. Interfaces and DTOs

### IVectorRetriever

Introduce an application interface exposing the existing vector retrieval operation:

- Query
- Optional TopK
- CancellationToken
- Optional source filter

Its method signature should remain compatible with the current `KnowledgeRetriever.SearchAsync` implementation.

### IKnowledgeRetriever

Keep the existing public contract unchanged.

`HybridKnowledgeRetriever` becomes its implementation in the DI container.

### RetrievedChunk

Replace `SimilarityScore` with `RelevanceScore`.

The score represents the ranking score produced by the active retrieval strategy:

- Vector retrieval: cosine similarity.
- Hybrid retrieval: RRF score.

`KeywordSearchResult.LexicalScore` remains available for keyword-specific diagnostics.

All existing references to `SimilarityScore` must be reviewed and migrated.

## 5. Hybrid Retrieval Configuration

Introduce `HybridRetrievalOptions`.

Proposed configuration:

```json
{
  "HybridRetrieval": {
    "CandidateTopK": 20,
    "RrfConstant": 60
  }
}
```

Responsibilities:

| Setting                                     | Responsibility                          |
| ------------------------------------------- | --------------------------------------- |
| `RetrievalOptions.TopK`                   | Final number of results returned to RAG |
| `RetrievalOptions.MinimumSimilarityScore` | Existing vector similarity threshold    |
| `HybridRetrievalOptions.CandidateTopK`    | Candidates requested from each engine   |
| `HybridRetrievalOptions.RrfConstant`      | RRF ranking constant                    |

Validation:

- `CandidateTopK`: between 1 and `RetrievalLimits.MaximumTopK` (20).
- `RrfConstant`: strictly greater than zero.
- Validate options at application startup.

The vector similarity threshold remains applied inside vector retrieval. It must not be applied to the RRF score.

## 6. Parallel Execution

Both retrieval operations must start before awaiting their completion.

```csharp
var vectorTask = vectorRetriever.SearchAsync(
    query,
    candidateTopK,
    cancellationToken,
    sourceFilter);

var keywordTask = keywordStore.SearchAsync(
    query,
    candidateTopK,
    cancellationToken,
    sourceFilter);

await Task.WhenAll(vectorTask, keywordTask);
```

Both engines receive:

- The same query.
- CandidateTopK = 20.
- The same source filter.
- The same cancellation token.

Parallel execution reduces the retrieval waiting time compared with sequential execution.

### Failure policy

Initial policy: strict failure.

- Both searches succeed: execute fusion.
- Either search fails: hybrid retrieval fails.
- Cancellation: propagate cancellation.

No silent fallback to a single engine is introduced in this iteration.

## 7. Reciprocal Rank Fusion

Use Reciprocal Rank Fusion with:

`RrfConstant = 60`

Formula:

\[
RRF(d)=\sum_{r \in R}\frac{1}{60+rank_r(d)}
\]

Ranks start at 1.

A document appearing in both result lists receives contributions from both engines.

A document appearing in only one list receives a contribution from that engine.

### Example

| Document | Vector rank | Keyword rank |   RRF score |
| -------- | ----------: | -----------: | ----------: |
| A        |           1 |            3 | 1/61 + 1/63 |
| B        |           2 |           — |        1/62 |
| C        |          — |            1 |        1/61 |

### Deduplication

Use the following identity:

`(DocumentId, ChunkIndex)`

When a chunk appears in both result lists:

- Keep one result.
- Sum both RRF contributions.
- Preserve the vector result's `DocumentChunk` as the canonical payload.

### Final ranking

1. Merge both result lists.
2. Deduplicate by chunk identity.
3. Calculate the RRF score.
4. Sort by descending RRF score.
5. Resolve equal scores deterministically using:
   - Source (ordinal).
   - DocumentId (ordinal).
   - ChunkIndex.
6. Apply final TopK.

The final TopK remains controlled by the existing retrieval configuration or caller parameter.

## 8. Dependency Injection

Preserve the existing retrieval lifetimes.

Expected registrations:

```csharp
services.AddSingleton<IVectorStore, InMemoryVectorStore>();
services.AddSingleton<IKeywordStore, InMemoryKeywordStore>();

services.AddScoped<IVectorRetriever, KnowledgeRetriever>();
services.AddScoped<IKnowledgeRetriever, HybridKnowledgeRetriever>();
```

`KnowledgeRetriever` must no longer be registered as the `IKnowledgeRetriever` implementation.

The existing scoped lifetime of the retrieval service is preserved.

Other infrastructure registrations must remain unchanged.

## 9. Testing Strategy

### Unit tests — HybridKnowledgeRetriever

Cover:

- Vector-only results.
- Keyword-only results.
- Results present in both engines.
- Correct RRF score calculation.
- Deduplication.
- Deterministic ordering for equal scores.
- Empty results from both engines.
- Final TopK.
- CandidateTopK passed to both engines.
- Source filter propagation.
- Cancellation propagation.
- Failure of either retrieval engine.
- Parallel execution: both operations start before either completes.

### Options tests

Validate:

- Valid default configuration.
- CandidateTopK below minimum.
- CandidateTopK above maximum.
- Invalid RRF constant.

### Integration tests

Verify that:

- HybridKnowledgeRetriever is used by the existing RAG pipeline.
- RagService continues consuming `IKnowledgeRetriever`.
- Retrieved context remains compatible with the existing AI generation flow.

Unit tests must use fakes or mocks. They must not require a running Ollama instance.

## 10. Retrieval Evaluation

Compare three strategies using the same corpus and questions:

1. Vector Search.
2. Keyword Search.
3. Hybrid Search.

Evaluate:

- HitRate@K.
- Recall@K.
- Precision@K.
- Mean Reciprocal Rank (MRR).
- Behavior on questions with insufficient supporting information.

Hybrid Search must demonstrate measurable value; improvement must not be assumed.

## 11. Expected Files

### New files

```text
Application/
├── Interfaces/
│   └── IVectorRetriever.cs
└── Options/
    └── HybridRetrievalOptions.cs

Infrastructure/
└── Retrieval/
    └── HybridKnowledgeRetriever.cs

Infrastructure.Tests/
└── Retrieval/
    ├── HybridKnowledgeRetrieverTests.cs
    └── HybridSearchIntegrationTests.cs
```

### Modified files

- `KnowledgeRetriever.cs`
- `RetrievedChunk.cs`
- `DependencieInjection.cs`
- `appsettings.json`
- Existing tests referencing `SimilarityScore`.
- Relevant documentation.

## 12. Implementation Boundaries

This iteration focuses exclusively on Hybrid Search.

Out of scope:

- Replacing the in-memory stores with an external vector database.
- Adding Elasticsearch or another search engine.
- Introducing reranking models.
- Implementing automatic fallback between retrieval engines.
- Changing the RAG generation pipeline.
- Adding unrelated AI or infrastructure features.

## 13. Acceptance Criteria

Day 4 is complete when:

- Both retrieval engines execute in parallel.
- RRF combines their results correctly.
- Duplicate chunks are merged correctly.
- Final TopK is respected.
- Existing RAG integration remains functional.
- Options are validated.
- Unit and integration tests pass.
- Build succeeds.
- No unintended changes are introduced.
- Retrieval evaluation can compare all three strategies.
