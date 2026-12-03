using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;
using Vitarish.Search.Infrastructure;

namespace Vitarish.Search.Tests;

public sealed class RestrictedSearchIndexTests
{
    private static readonly string Index = SearchIndexName.RestrictedPrefix + "fixture";
    private const string Tenant = "fixture-practice";

    [Fact]
    public async Task PrivateIndexCannotBeReachedViaUnregisteredOrGenericPaths()
    {
        await using var container = Services().BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        var generic = scope.ServiceProvider.GetRequiredService<ISearchService>();
        var restricted = scope.ServiceProvider.GetRequiredService<IRestrictedSearchIndex>();
        Assert.Empty((await generic.SearchAsync(Index, "fixture", new SearchOptions())).Items);
        Assert.Empty((await generic.SearchAsync(null, "fixture", new SearchOptions())).Items);
        Assert.Empty(await generic.GetIndexStatusAsync());
        Assert.Empty(generic.GetIndexPolicyReports());
        await Assert.ThrowsAsync<ArgumentException>(() => generic.RebuildIndexAsync(Index));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            restricted.SearchAsync(Index, "fixture", new SearchOptions(), default));
    }

    [Fact]
    public async Task AnAuthorizedIndexerStillCannotOverrideItsTenant()
    {
        var policy = new Mock<IRestrictedSearchIndexAccess>();
        policy.SetupGet(access => access.IndexName).Returns(Index);
        policy.Setup(access => access.IsAllowedAsync(Tenant, RestrictedSearchOperation.Write, default)).ReturnsAsync(true);
        var services = Services();
        services.AddSingleton(policy.Object);
        await using var container = services.BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        var index = scope.ServiceProvider.GetRequiredService<IRestrictedSearchIndex>();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => index.IndexAsync(Index,
            [new SearchDocument { Id = "fixture", Title = "Fixture", TenantId = "other", Type = "fixture" }], default));
        policy.Verify(access => access.IsAllowedAsync(Tenant, RestrictedSearchOperation.Write, default), Times.Once);
    }

    [Fact]
    public async Task RestrictedSearchRequestsLocationsWithoutLoadingEvidenceText()
    {
        var policy = new Mock<IRestrictedSearchIndexAccess>();
        policy.SetupGet(access => access.IndexName).Returns(Index);
        policy.Setup(access => access.IsAllowedAsync(Tenant, RestrictedSearchOperation.Read, default)).ReturnsAsync(true);
        var invoker = new InMemoryRequestInvoker(
            """{"hits":{"total":{"value":0,"relation":"eq"},"hits":[]}}"""u8.ToArray(), 200,
            null, "application/json", new Dictionary<string, IEnumerable<string>> { ["x-elastic-product"] = ["Elasticsearch"] });
        Uri? requestUri = null;
        var settings = new ElasticsearchClientSettings(invoker).OnRequestCompleted(call => requestUri = call.Uri);
        var services = Services();
        services.AddSingleton(policy.Object);
        services.AddSingleton(new ElasticsearchClient(settings));
        await using var container = services.BuildServiceProvider();
        await using var scope = container.CreateAsyncScope();
        var index = scope.ServiceProvider.GetRequiredService<IRestrictedSearchIndex>();

        var result = await index.SearchAsync(Index, "fixture", new SearchOptions(), default);

        Assert.Empty(result.Items);
        Assert.NotNull(requestUri);
        Assert.Contains("_source_excludes=body,semanticText", Uri.UnescapeDataString(requestUri.Query));
    }

    private static IServiceCollection Services()
    {
        var context = new Mock<IRequestContext>();
        context.SetupGet(request => request.TenantId).Returns(Tenant);
        return new ServiceCollection().AddLogging().AddOptions()
            .AddSingleton(context.Object).AddSearchInfrastructure();
    }
}
