
# Week 11 — Comparative Retrieval Evaluation

## 1. Objective

The objective of this evaluation is to compare three retrieval strategies implemented during Week 11:

- Vector Search
- BM25 Keyword Search
- Hybrid Search using Reciprocal Rank Fusion (RRF)

The evaluation focuses on retrieval effectiveness, ranking quality, and the ability to retrieve relevant knowledge chunks for a given question.

The goal is not to assume that Hybrid Search is superior, but to evaluate whether combining semantic and lexical retrieval provides measurable benefits over each individual strategy.

## 2. Evaluation Environment

All three retrieval strategies were evaluated using the same dataset, corpus, chunking configuration, and relevance annotations.

### 2.1 Corpus

The evaluation corpus contains three Markdown documents:

- `support-faq.md`
- `product-guide.md`
- `troubleshooting.md`

The corpus was loaded once and indexed using the same document chunks for all retrieval strategies.

| Property | Value |
|---|---|
| Number of documents | 3 |
| Total chunks | 6 |
| Unique annotated relevant chunks | 4 |
| Positive evaluation questions | 5 |
| Negative evaluation questions | 2 |

The evaluation dataset contains five questions with annotated relevant chunks and two questions for which the expected answer is not available in the corpus.

### 2.2 Chunking Configuration

| Parameter | Value |
|---|---:|
| Chunk size | 800 |
| Chunk overlap | 100 |

The same chunking configuration was applied to all retrieval strategies to ensure a consistent comparison.

### 2.3 Retrieval Strategies

**Vector Search**

Uses semantic similarity between question embeddings and indexed document chunk embeddings.

Embedding model:

- `nomic-embed-text:latest`

Embedding dimensions:

- 768

**BM25 Keyword Search**

Uses lexical matching and BM25 scoring to identify chunks containing relevant terms.

The implementation uses the existing `InMemoryKeywordStore`.

**Hybrid Search**

Combines Vector Search and BM25 Keyword Search using Reciprocal Rank Fusion.

Configuration:

| Parameter | Value |
|---|---:|
| Candidate Top K per engine | 20 |
| RRF constant | 60 |
| Final evaluation K values | 3 and 5 |

The hybrid retriever executes both retrieval engines in parallel, merges their candidates, removes duplicates, and ranks the results using RRF.

## 3. Evaluation Metrics

The following metrics were used:

### Precision@K

Measures the proportion of retrieved chunks that are relevant within the top K results.

`Precision@K = Relevant retrieved chunks / K`

### Recall@K

Measures the proportion of annotated relevant chunks retrieved within the top K results.

`Recall@K = Retrieved relevant chunks / Total annotated relevant chunks`

### HitRate@K

Measures whether at least one annotated relevant chunk appears in the top K results.

### Mean Reciprocal Rank (MRR)

Measures how highly the first annotated relevant result is ranked.

`MRR = 1 / Rank of the first relevant result`

For this single-query evaluation, the reported reciprocal rank is the reciprocal rank of that query's first relevant result. The aggregate MRR is the mean across the five positive queries.

### Important Dataset Limitation

Each positive evaluation question currently has exactly one annotated relevant chunk.

Consequently, Recall@K and HitRate@K produce identical values for this dataset.

This is a limitation of the current relevance annotations, not an implementation defect.

## 4. Positive Query Results

Five positive questions were evaluated against all three retrieval strategies.

| # | Evaluation Question | Expected Relevant Chunk |
|---|---|---|
| 1 | How can a user reset their Demo Portal password? | `support-faq.md::chunk-0000` |
| 2 | How long is a Demo Portal account locked after failed login attempts? | `support-faq.md::chunk-0000` |
| 3 | What is the default low-stock threshold in Atlas Inventory? | `product-guide.md::chunk-0000` |
| 4 | Which user role can modify inventory settings and manage users? | `product-guide.md::chunk-0001` |
| 5 | How should a user resolve error INV-001? | `troubleshooting.md::chunk-0000` |

### 4.1 Ranking Observations

All three retrieval strategies successfully returned the annotated relevant chunk at rank 1 for all five positive questions.

| Strategy | Relevant Chunk at Rank 1 |
|---|---:|
| Vector Search | 5 / 5 |
| BM25 Keyword Search | 5 / 5 |
| Hybrid Search | 5 / 5 |

No ranking difference was observed between the three strategies on the positive evaluation dataset.

## 5. Comparative Metrics

### 5.1 Results at K = 3

| Strategy | Precision@3 | Recall@3 | HitRate@3 | MRR |
|---|---:|---:|---:|---:|
| Vector Search | 0.333 | 1.000 | 1.000 | 1.000 |
| BM25 Keyword Search | 0.333 | 1.000 | 1.000 | 1.000 |
| Hybrid Search | 0.333 | 1.000 | 1.000 | 1.000 |

### 5.2 Results at K = 5

| Strategy | Precision@5 | Recall@5 | HitRate@5 | MRR |
|---|---:|---:|---:|---:|
| Vector Search | 0.200 | 1.000 | 1.000 | 1.000 |
| BM25 Keyword Search | 0.200 | 1.000 | 1.000 | 1.000 |
| Hybrid Search | 0.200 | 1.000 | 1.000 | 1.000 |

### 5.3 Interpretation

All three strategies achieved identical metrics.

The annotated relevant chunk was consistently ranked first for every positive question.

The Precision@K values decrease when K increases because the number of retrieved chunks increases while the dataset contains only one annotated relevant chunk per question.

These results demonstrate that all three strategies successfully retrieve the known relevant chunks in this small evaluation corpus.

However, they do not demonstrate that Hybrid Search provides better retrieval quality than Vector Search or BM25.

The dataset is currently too small and straightforward to establish a meaningful performance advantage.

## 6. Negative Query Results

Two negative questions were evaluated.

These questions intentionally target information that is not available in the evaluation corpus.

| # | Negative Question |
|---|---|
| 1 | What is the monthly subscription price of Atlas Inventory? |
| 2 | Which database engine does Atlas Inventory use in production? |

### 6.1 Retrieval Observations

Both negative questions returned candidate chunks from the retrieval strategies.

The observed result counts were:

| Strategy | Negative Query 1 | Negative Query 2 |
|---|---:|---:|
| Vector Search | 4 | 4 |
| BM25 Keyword Search | 5 | 5 |
| Hybrid Search | 5 | 5 |

### 6.2 Interpretation

The fact that a retrieval strategy returns chunks for a negative question does not automatically mean that every returned chunk is a false positive.

A retrieved chunk may contain related terminology without providing evidence that answers the question.

The current evaluation dataset does not contain human-reviewed relevance judgments for every negative-query candidate.

Therefore, these results should be interpreted as evidence that retrieval alone does not guarantee answerability detection.

A separate answerability or confidence mechanism is needed to determine whether the retrieved context actually supports an answer.

Potential future improvements include:

- Context relevance evaluation.
- Minimum evidence or confidence thresholds.
- Explicit insufficient-context detection.
- Human-reviewed relevance annotations for negative queries.

## 7. Technical Validation

The comparative diagnostic was executed successfully using the local Ollama environment.

The complete solution regression was also executed:

```powershell
dotnet test .\EnterpriseAIAssistant.slnx
```

Final regression results:

| Result | Count |
|---|---:|
| Total tests | 291 |
| Passed | 290 |
| Failed | 0 |
| Skipped | 1 |

The skipped test is:

`InMemoryMemoryServiceTests.Memory_ShouldPersistAcrossProcessRestarts`

This test is intentionally skipped because the current in-memory memory implementation does not provide persistence across process restarts.

The skipped test is unrelated to the Week 11 retrieval implementation.

### Validation Summary

- Vector Search baseline validated.
- BM25 Keyword Search validated.
- Hybrid Search with RRF validated.
- Hybrid retrieval unit tests passed.
- Hybrid retrieval integration test with Ollama passed.
- Comparative retrieval diagnostic passed.
- Full solution regression completed with zero failing tests.

## 8. Limitations

The evaluation has several limitations:

1. The corpus contains only three documents and six chunks.
2. Only five positive questions are available.
3. Each positive question has exactly one annotated relevant chunk.
4. Negative-query candidates have not been individually reviewed by a human.
5. All three retrieval strategies achieve perfect ranking on the positive questions, leaving no measurable difference between them.
6. The evaluation does not measure retrieval latency, throughput, or resource consumption.

The reported metrics should therefore be considered baseline results for the current synthetic evaluation dataset, not general evidence of retrieval quality in production.

## 9. Conclusions

The Week 11 comparative evaluation confirms that:

- Vector Search successfully retrieves the annotated relevant chunks.
- BM25 Keyword Search successfully retrieves the annotated relevant chunks.
- Hybrid Search successfully retrieves the annotated relevant chunks.
- All three strategies rank the expected relevant chunk first for all five positive questions.
- No measurable ranking improvement from Hybrid Search was observed on the current dataset.
- Negative-query evaluation highlights the need for a separate answerability detection mechanism.

Hybrid Search remains a useful retrieval architecture because it combines semantic and lexical matching in a single ranking pipeline.

However, its superiority over individual retrieval strategies has not been demonstrated by the current evaluation.

A larger and more diverse dataset, multiple relevant chunks per question, human-reviewed relevance judgments, and answerability evaluation are required for a more meaningful comparison.

## 10. Week 11 Outcome

The comparative retrieval evaluation was successfully implemented and executed.

The three retrieval strategies are operational and covered by automated tests.

The evaluation results are documented as a baseline for future RAG improvements.

**Week 11 retrieval evaluation status: Completed.**
