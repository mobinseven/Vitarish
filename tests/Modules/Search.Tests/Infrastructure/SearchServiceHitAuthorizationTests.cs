using System.Text;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;
using Vitarish.Search.Domain.Options;
using Vitarish.Search.Infrastructure.Services;

namespace Search.Tests.Infrastructure;

public sealed class SearchServiceHitAuthorizationTests
{
    private const string ProtectedIndex = "sea.events";
    private const string TenantWideIndex = "contents.items";
    private const string Tenant = "tenant-a";

    [Fact]
    public async Task Owner_authorized_hits_are_withheld_when_no_owner_authorizer_is_registered()
    {
        SearchService service = CreateService(ProtectedIndex, SearchIndexReadAccess.OwnerAuthorized, authorizers: []);

        SearchResult result = await service.SearchAsync(ProtectedIndex, "appointment", new SearchOptions());

        result.Items.Should().BeEmpty();
        result.TotalCount.Should().Be(0, "the engine total counts documents the caller may not read");
    }

    [Fact]
    public async Task Owner_authorized_hits_are_limited_to_what_the_owner_allows_in_ranking_order()
    {
        RecordingAuthorizer owner = new(ProtectedIndex, allowed: ["c", "a"]);
        SearchService service = CreateService(ProtectedIndex, SearchIndexReadAccess.OwnerAuthorized, [owner]);

        SearchResult result = await service.SearchAsync(ProtectedIndex, "appointment", new SearchOptions());

        result.Items.Select(item => item.Id).Should().Equal("a", "c");
        result.TotalCount.Should().Be(2);
        owner.ReceivedIds.Should().Equal("a", "b", "c");
    }

    [Fact]
    public async Task Owner_authorized_pages_count_readable_hits_and_say_whether_more_remain()
    {
        RecordingAuthorizer owner = new(ProtectedIndex, allowed: ["b", "c"]);
        SearchService service = CreateService(ProtectedIndex, SearchIndexReadAccess.OwnerAuthorized, [owner]);

        SearchResult first = await service.SearchAsync(ProtectedIndex, "appointment", new SearchOptions { Limit = 1 });
        SearchResult second = await service.SearchAsync(ProtectedIndex, "appointment", new SearchOptions { Skip = 1, Limit = 1 });

        first.Items.Select(item => item.Id).Should().Equal("b");
        first.HasMore.Should().BeTrue("a readable hit follows the page, although the engine page held an unreadable one first");
        first.TotalCount.Should().Be(2);
        second.Items.Select(item => item.Id).Should().Equal("c");
        second.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task An_owner_authorized_search_authorizes_no_more_hits_than_the_largest_page()
    {
        RecordingAuthorizer owner = new(ProtectedIndex, allowed: []);
        SearchService service = CreateService(ProtectedIndex, SearchIndexReadAccess.OwnerAuthorized, [owner],
            hitIds: [.. Enumerable.Range(0, 20).Select(index => $"hit-{index}")]);

        SearchResult result = await service.SearchAsync(ProtectedIndex, "appointment", new SearchOptions { Limit = 19 });

        result.Items.Should().BeEmpty();
        result.HasMore.Should().BeFalse("the scan window is spent, so the service cannot claim more readable hits");
        owner.ReceivedIds.Should().HaveCount(SearchOptions.MaxLimit,
            "every engine batch is full and unreadable, so only the scan bound stops the search");
    }

    [Fact]
    public async Task Hits_are_withheld_when_more_than_one_owner_claims_the_index()
    {
        SearchService service = CreateService(ProtectedIndex, SearchIndexReadAccess.OwnerAuthorized,
            [new RecordingAuthorizer(ProtectedIndex, ["a", "b", "c"]), new RecordingAuthorizer(ProtectedIndex, ["a", "b", "c"])]);

        SearchResult result = await service.SearchAsync(ProtectedIndex, "appointment", new SearchOptions());

        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Tenant_wide_hits_are_returned_without_an_owner_decision()
    {
        SearchService service = CreateService(TenantWideIndex, SearchIndexReadAccess.TenantMembers, authorizers: []);

        SearchResult result = await service.SearchAsync(TenantWideIndex, "appointment", new SearchOptions());

        result.Items.Select(item => item.Id).Should().Equal("a", "b", "c");
        result.TotalCount.Should().Be(3);
        result.HasMore.Should().BeFalse();
    }

    [Fact]
    public void An_index_provider_that_declares_nothing_is_owner_authorized()
    {
        ISearchIndexProvider provider = new UndeclaredProvider();

        provider.ReadAccess.Should().Be(SearchIndexReadAccess.OwnerAuthorized);
    }

    private static SearchService CreateService(
        string indexName, SearchIndexReadAccess readAccess, IReadOnlyList<ISearchHitAuthorizer> authorizers,
        IReadOnlyList<string>? hitIds = null)
    {
        IReadOnlyList<string> ids = hitIds ?? ["a", "b", "c"];
        string hits = string.Join(',', ids.Select(id =>
            $$$"""{"_index":"vitarish-{{{indexName}}}","_id":"{{{id}}}","_score":1.0,"_source":{"id":"{{{id}}}","title":"Item {{{id}}}","tenantId":"{{{Tenant}}}","type":"event"}}"""));
        byte[] response = Encoding.UTF8.GetBytes(
            $$$"""{"took":1,"timed_out":false,"_shards":{"total":1,"successful":1,"skipped":0,"failed":0},"hits":{"total":{"value":{{{ids.Count}}},"relation":"eq"},"hits":[{{{hits}}}]}}""");

        return new SearchService(
            new ElasticsearchClient(new ElasticsearchClientSettings(
                new InMemoryRequestInvoker(response, 200, null, "application/json", new Dictionary<string, IEnumerable<string>>
                {
                    ["x-elastic-product"] = ["Elasticsearch"]
                }))),
            [new DeclaredProvider(indexName, readAccess)],
            Options.Create(new ElasticSearchOptions { DefaultIndexPrefix = "vitarish-" }),
            authorizers,
            Mock.Of<IRequestContext>(context => context.TenantId == Tenant),
            NullLogger<SearchService>.Instance);
    }

    private sealed class DeclaredProvider(string indexName, SearchIndexReadAccess readAccess) : ISearchIndexProvider
    {
        public string IndexName => indexName;

        public SearchIndexReadAccess ReadAccess => readAccess;

        public Task<IReadOnlyList<SearchDocument>> GetDocumentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SearchDocument>>([]);
    }

    private sealed class UndeclaredProvider : ISearchIndexProvider
    {
        public string IndexName => ProtectedIndex;

        public Task<IReadOnlyList<SearchDocument>> GetDocumentsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SearchDocument>>([]);
    }

    private sealed class RecordingAuthorizer(string indexName, IReadOnlyCollection<string> allowed) : ISearchHitAuthorizer
    {
        public List<string> ReceivedIds { get; } = [];

        public IReadOnlyCollection<string> IndexNames { get; } = [indexName];

        public Task<IReadOnlySet<string>> FilterReadableAsync(
            string index, IReadOnlyList<SearchDocument> hits, CancellationToken cancellationToken)
        {
            ReceivedIds.AddRange(hits.Select(hit => hit.Id));
            return Task.FromResult<IReadOnlySet<string>>(allowed.ToHashSet(StringComparer.Ordinal));
        }
    }
}
