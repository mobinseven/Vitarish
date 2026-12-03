using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class PublishResearchReportTests
{
    [Fact]
    public async Task CommitsApprovedMeasuresWithTheCheckedHistoryVersion()
    {
        var fixture = new PublicationFixture();

        Assert.Equal(ResearchPublicationOutcome.Published, await fixture.PublishAsync());
        Assert.Equal(50m, Assert.Single(fixture.PublishedMeasures!).Percentage);
        Assert.Equal(3, fixture.Audited.Count);
        Assert.Equal(fixture.Candidate.RevisionId.ToString("N"), fixture.Audited.Last().Scope.Revision);
        Assert.Equal(7, fixture.CommittedHistoryVersion);
    }

    [Theory]
    [InlineData(ResearchDecisionStatus.Pending)]
    [InlineData(ResearchDecisionStatus.Denied)]
    [InlineData(ResearchDecisionStatus.Revoked)]
    [InlineData(ResearchDecisionStatus.Unavailable)]
    public async Task UnapprovedReleaseNeverCommits(ResearchDecisionStatus status)
    {
        var fixture = new PublicationFixture { Confirmation = status };

        Assert.Equal(ResearchPublicationOutcome.Unavailable, await fixture.PublishAsync());
        Assert.Null(fixture.PublishedMeasures);
    }

    [Fact]
    public async Task ApprovedReleaseStillRequiresCoverageAndDisclosureSafety()
    {
        var fixture = new PublicationFixture();
        Assert.Equal(ResearchPublicationOutcome.Incomplete,
            await fixture.PublishAsync(fixture.Candidate with { HasCompleteCoverage = false }));
        Assert.Empty(fixture.Audited);

        Assert.Equal(ResearchPublicationOutcome.Withheld,
            await fixture.PublishAsync(fixture.Candidate with { Contributions = fixture.Candidate.Contributions.Skip(1).ToArray() }));
        Assert.Null(fixture.PublishedMeasures);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceOrHistoryChangePreventsPublication(bool changeSource)
    {
        var fixture = new PublicationFixture { ChangeSource = changeSource, HistoryMatches = changeSource };

        Assert.Equal(ResearchPublicationOutcome.Superseded, await fixture.PublishAsync());
        Assert.Null(fixture.PublishedMeasures);
    }

    private sealed class PublicationFixture :
        TimeProvider, IResearchDecisionProvider, IResearchDecisionAudit, IResearchInventory, IResearchPublicationLedger
    {
        private const string Completed = "completed";
        private const string Open = "open";
        private static readonly DateTimeOffset Now = new(2026, 7, 2, 0, 0, 0, TimeSpan.Zero);
        private static readonly ResearchInventoryWatermark Watermark = new("fixture-practice", 10, 10);
        private int captures;

        public ResearchPublicationCandidate Candidate { get; } = new(
            Guid.NewGuid(),
            new(new(Guid.NewGuid(), 1), Cells(Completed, Open),
                [new("completion", Cells(Completed), Cells(Completed, Open), 1)], 10, TimeSpan.FromDays(1)),
            new(new(2026, 4, 1), new(2026, 7, 1)), Watermark, Now, Now.AddDays(-1), true,
            Enumerable.Range(0, 20).Select(i => new ResearchContribution(Guid.NewGuid(), i < 10 ? Completed : Open)).ToArray());

        public List<ResearchDecision> Audited { get; } = [];
        public IReadOnlyList<ResearchComputedMeasure>? PublishedMeasures { get; private set; }
        public long? CommittedHistoryVersion { get; private set; }
        public ResearchDecisionStatus Confirmation { get; init; } = ResearchDecisionStatus.Approved;
        public bool ChangeSource { get; init; }
        public bool HistoryMatches { get; init; } = true;

        public override DateTimeOffset GetUtcNow() => Now;

        public Task<ResearchPublicationOutcome> PublishAsync(ResearchPublicationCandidate? candidate = null) =>
            new PublishResearchReport(this, this, this, this, this).ExecuteAsync(candidate ?? Candidate, default);

        public Task<ResearchDecision> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken) =>
            Task.FromResult(new ResearchDecision(scope,
                scope.Operation == ResearchDecisionOperation.ConfirmPublication ? Confirmation : ResearchDecisionStatus.Approved,
                "fixture", Guid.NewGuid().ToString("N"), Now.AddMinutes(1), "publication"));

        public Task RecordAsync(ResearchDecision decision, CancellationToken cancellationToken)
        {
            Audited.Add(decision);
            return Task.CompletedTask;
        }

        public Task<ResearchInventoryWatermark> CaptureAsync(CancellationToken cancellationToken) =>
            Task.FromResult(++captures == 2 && ChangeSource ? Watermark with { HighestSequence = 11 } : Watermark);

        public Task<IReadOnlyList<ResearchInventorySource>> ReadSourcesAsync(
            ResearchSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ResearchInventoryChange>> ReadChangesAsync(
            ResearchInventoryWatermark through, long afterSequence, int pageSize, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ResearchPublicationHistory?> ReadHistoryAsync(
            ResearchPublicationCandidate candidate, CancellationToken cancellationToken) =>
            Task.FromResult<ResearchPublicationHistory?>(new(7, []));

        public Task<bool> TryPublishAsync(
            ResearchPublicationCandidate candidate, long expectedHistoryVersion,
            IReadOnlyList<ResearchComputedMeasure> measures, ResearchDecision publicationDecision,
            CancellationToken cancellationToken)
        {
            if (HistoryMatches)
            {
                PublishedMeasures = measures;
                CommittedHistoryVersion = expectedHistoryVersion;
            }

            return Task.FromResult(HistoryMatches);
        }

        private static HashSet<string> Cells(params string[] cells) => new(cells, StringComparer.Ordinal);
    }
}
