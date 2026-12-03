using FluentAssertions;
using Moq;
using Vitarish.Sea.Application.Abstractions;
using Vitarish.Sea.Application.Agents;
using Vitarish.Sea.Infrastructure.SearchProviders;
using Vitarish.Search.Domain.Models;

namespace Sea.Tests.SearchProviders;

public sealed class SeaSearchHitAuthorizerTests
{
    private static readonly Guid ReadableEvent = Guid.Parse("9d5b0c2e-0f3a-4a53-8b8e-0d0a43c1a001");
    private static readonly Guid UnreadableEvent = Guid.Parse("9d5b0c2e-0f3a-4a53-8b8e-0d0a43c1a002");

    [Fact]
    public async Task Event_hits_are_limited_to_events_the_subject_may_read()
    {
        Mock<ISeaResourceAccess> access = new(MockBehavior.Strict);
        access.Setup(a => a.CanReadEventAsync(ReadableEvent, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        access.Setup(a => a.CanReadEventAsync(UnreadableEvent, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        Mock<ISeaManagementAccessEvaluator> evaluator = new();
        SeaSearchHitAuthorizer authorizer = new(access.Object, evaluator.Object);

        IReadOnlySet<string> readable = await authorizer.FilterReadableAsync(
            SeaEventsSearchProvider.IndexNameValue,
            [Hit(ReadableEvent.ToString()), Hit(UnreadableEvent.ToString()), Hit("not-a-sea-id")],
            CancellationToken.None);

        readable.Should().BeEquivalentTo(new[] { ReadableEvent.ToString() });
        evaluator.Verify(e => e.PrimeEventRolesAsync(
            It.Is<IEnumerable<Guid>>(ids => ids.Order().SequenceEqual(new[] { ReadableEvent, UnreadableEvent }.Order())),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(SeaProjectsSearchProvider.IndexNameValue)]
    [InlineData(SeaProceduresSearchProvider.IndexNameValue)]
    [InlineData(SeaAttachmentsSearchProvider.IndexNameValue)]
    public async Task Other_Sea_indexes_use_their_own_resource_read_decision(string indexName)
    {
        Mock<ISeaResourceAccess> access = new(MockBehavior.Strict);
        access.Setup(a => a.CanReadProjectAsync(ReadableEvent, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        access.Setup(a => a.CanReadProcedureAsync(ReadableEvent, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        access.Setup(a => a.CanReadAttachmentAsync(ReadableEvent, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        SeaSearchHitAuthorizer authorizer = new(access.Object, Mock.Of<ISeaManagementAccessEvaluator>());

        IReadOnlySet<string> readable = await authorizer.FilterReadableAsync(
            indexName, [Hit(ReadableEvent.ToString())], CancellationToken.None);

        readable.Should().ContainSingle().Which.Should().Be(ReadableEvent.ToString());
        access.Verify(a => a.CanReadEventAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Hits_of_an_index_Sea_does_not_own_are_withheld()
    {
        Mock<ISeaResourceAccess> access = new(MockBehavior.Strict);
        SeaSearchHitAuthorizer authorizer = new(access.Object, Mock.Of<ISeaManagementAccessEvaluator>());

        IReadOnlySet<string> readable = await authorizer.FilterReadableAsync(
            "contents.items", [Hit(ReadableEvent.ToString())], CancellationToken.None);

        readable.Should().BeEmpty();
    }

    [Fact]
    public void The_authorizer_claims_exactly_the_Sea_indexes()
    {
        SeaSearchHitAuthorizer authorizer = new(Mock.Of<ISeaResourceAccess>(), Mock.Of<ISeaManagementAccessEvaluator>());

        authorizer.IndexNames.Should().BeEquivalentTo(new[]
        {
            SeaProjectsSearchProvider.IndexNameValue,
            SeaProceduresSearchProvider.IndexNameValue,
            SeaEventsSearchProvider.IndexNameValue,
            SeaAttachmentsSearchProvider.IndexNameValue
        });
    }

    private static SearchDocument Hit(string id) => new() { Id = id, Title = "Hit", TenantId = "tenant-a", Type = "event" };
}
