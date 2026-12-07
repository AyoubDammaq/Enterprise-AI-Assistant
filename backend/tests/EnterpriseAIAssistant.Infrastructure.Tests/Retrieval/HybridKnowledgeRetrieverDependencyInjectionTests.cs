using EnterpriseAIAssistant.Application.Interfaces;
using EnterpriseAIAssistant.Infrastructure.Extensions;
using EnterpriseAIAssistant.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAIAssistant.Infrastructure.Tests.Retrieval;

public sealed class HybridKnowledgeRetrieverDependencyInjectionTests
{
    [Fact]
    public void AddInfrastructure_ShouldResolveHybridRetrieverWithCorrectDependencies()
    {
        // Arrange
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Retrieval:TopK"] = "5",
                ["Retrieval:MinimumSimilarityScore"] = "0.5",
                ["HybridRetrieval:CandidateTopK"] = "20",
                ["HybridRetrieval:RrfConstant"] = "60"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();

        services.AddInfrastructure(configuration);

        // Act
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var hybridRetriever = scope.ServiceProvider
            .GetRequiredService<IKnowledgeRetriever>();

        var vectorRetriever = scope.ServiceProvider
            .GetRequiredService<IVectorRetriever>();

        var keywordStore = scope.ServiceProvider
            .GetRequiredService<IKeywordStore>();

        // Assert
        Assert.IsType<HybridKnowledgeRetriever>(hybridRetriever);
        Assert.IsType<KnowledgeRetriever>(vectorRetriever);
        Assert.NotNull(keywordStore);
    }
}
