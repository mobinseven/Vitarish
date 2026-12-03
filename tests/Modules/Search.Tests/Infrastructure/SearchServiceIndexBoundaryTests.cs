using System.Text;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;
using Vitarish.Search.Domain.Options;
using Vitarish.Search.Infrastructure;
using Vitarish.Search.Infrastructure.Services;

namespace Search.Tests.Infrastructure;

public sealed class SearchServiceIndexBoundaryTests
{
    private const string RegisteredIndex = "sea.events";
    private const string Tenant = "tenant-a";

    // The client refuses responses that do not identify the server as Elasticsearch.
    private static readonly Dictionary<string, IEnumerable<string>> ElasticsearchProductHeaders = new()
    {
        ["x-elastic-product"] = ["Elasticsearch"]
    };

    private static readonly byte[] EmptySearchResponse = Encoding.UTF8.GetBytes(
        """{"took":1,"timed_out":false,"_shards":{"total":1,"successful":1,"skipped":0,"failed":0},"hits":{"total":{"value":0,"relation":"eq"},"hits":[]}}""");

    [Theory]
    [InlineData("*")]
    [InlineData("sea.*")]
    [InlineData("sea.events,other-index")]
    [InlineData("unregistered.index")]
    public async Task Search_rejects_a_name_outside_the_registered_set_before_contacting_Elasticsearch(string indexName)
    {
        List<Uri> requests = [];
        SearchService service = CreateService(requests);

        Func<Task> search = () => service.SearchAsync(indexName, "appointment", new SearchOptions());

        await search.Should().ThrowAsync<InvalidOperationException>();
        requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Search_addresses_the_registered_index_by_its_declared_name()
    {
        List<Uri> requests = [];
        SearchService service = CreateService(requests);

        _ = await service.SearchAsync(" SEA.EVENTS ", "appointment", new SearchOptions());

        requests.Should().ContainSingle()
            .Which.AbsolutePath.Should().Be("/vitarish-sea.events/_search");
    }

    [Fact]
    public async Task Search_without_an_index_covers_only_registered_indexes()
    {
        List<Uri> requests = [];
        SearchService service = CreateService(requests);

        _ = await service.SearchAsync(null, "appointment", new SearchOptions());

        requests.Should().ContainSingle()
            .Which.AbsolutePath.Should().Be("/vitarish-sea.events/_search");
    }

    [Theory]
    [InlineData("*")]
    [InlineData("sea.events,other-index")]
    [InlineData("unregistered.index")]
    public async Task Index_and_delete_reject_a_name_outside_the_registered_set(string indexName)
    {
        List<Uri> requests = [];
        SearchService service = CreateService(requests);
        SearchDocument document = new() { Id = "1", Title = "Appointment", TenantId = Tenant, Type = "event" };

        Func<Task> index = () => service.IndexAsync(indexName, [document]);
        Func<Task> delete = () => service.DeleteAsync(indexName, new SearchDeleteOptions { TenantId = Tenant });

        await index.Should().ThrowAsync<InvalidOperationException>();
        await delete.Should().ThrowAsync<InvalidOperationException>();
        requests.Should().BeEmpty();
    }

    [Fact]
    public void Registered_client_streams_bodies_instead_of_buffering_them_for_debugging()
    {
        ServiceCollection services = new();
        _ = services.AddOptions<ElasticSearchOptions>();
        _ = services.AddSearchInfrastructure();
        using ServiceProvider provider = services.BuildServiceProvider();

        IRequestConfiguration settings = provider.GetRequiredService<ElasticsearchClient>().ElasticsearchClientSettings;

        settings.DisableDirectStreaming.Should().NotBe(true);
        settings.EnableTcpStats.Should().NotBe(true);
        settings.EnableThreadPoolStats.Should().NotBe(true);
    }

    private static SearchService CreateService(List<Uri> requests)
    {
        ElasticsearchClientSettings settings = new ElasticsearchClientSettings(
                new InMemoryRequestInvoker(EmptySearchResponse, 200, null, "application/json", ElasticsearchProductHeaders))
            .OnRequestCompleted(call => requests.Add(call.Uri!));

        return new SearchService(
            new ElasticsearchClient(settings),
            [new RegisteredProvider()],
            Options.Create(new ElasticSearchOptions { DefaultIndexPrefix = "vitarish-" }),
            [],
            Mock.Of<IRequestContext>(context => context.TenantId == Tenant),
            NullLogger<SearchService>.Instance);
    }

    private sealed class RegisteredProvider : ISearchIndexProvider
    {
        public string IndexName => RegisteredIndex;

        public Task<IReadOnlyList<SearchDocument>> GetDocumentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SearchDocument>>([]);
    }
}
