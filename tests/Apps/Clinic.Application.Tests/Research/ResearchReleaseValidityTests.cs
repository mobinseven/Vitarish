using Moq;
using Vitarish.Clinic.Application.Research;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class ResearchReleaseValidityTests
{
    private const string OriginalConfirmation = "original-confirmation";
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(ResearchDecisionOperation.RetrieveSource, ResearchDecisionStatus.Approved, true)]
    [InlineData(ResearchDecisionOperation.ApproveRuleset, ResearchDecisionStatus.Revoked, false)]
    [InlineData(ResearchDecisionOperation.ApproveDisclosurePolicy, ResearchDecisionStatus.Denied, false)]
    [InlineData(ResearchDecisionOperation.ConfirmPublication, ResearchDecisionStatus.Unavailable, false)]
    public async Task RevalidatesEveryRequiredDecision(
        ResearchDecisionOperation invalidOperation, ResearchDecisionStatus status, bool expected)
    {
        var release = CreateRelease();
        var inventory = new Mock<IResearchInventory>();
        inventory.Setup(x => x.CaptureAsync(default)).ReturnsAsync(release.SourceWatermark);
        var decisions = new Mock<IResearchDecisionProvider>();
        decisions.Setup(x => x.ResolveAsync(It.IsAny<ResearchDecisionScope>(), default))
            .ReturnsAsync((ResearchDecisionScope scope, CancellationToken _) => Approve(scope) with
            {
                Status = scope.Operation == invalidOperation ? status : ResearchDecisionStatus.Approved
            });

        Assert.Equal(expected, await new ResearchReleaseValidity(inventory.Object, decisions.Object, new Clock())
            .IsCurrentAsync(release, default));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsAChangedSourceOrReplacementConfirmation(bool sourceChanged)
    {
        var release = CreateRelease();
        var inventory = new Mock<IResearchInventory>();
        inventory.SetupSequence(x => x.CaptureAsync(default))
            .ReturnsAsync(release.SourceWatermark)
            .ReturnsAsync(sourceChanged
                ? release.SourceWatermark with { CommittedCount = release.SourceWatermark.CommittedCount + 1 }
                : release.SourceWatermark);
        var decisions = new Mock<IResearchDecisionProvider>();
        decisions.Setup(x => x.ResolveAsync(It.IsAny<ResearchDecisionScope>(), default))
            .ReturnsAsync((ResearchDecisionScope scope, CancellationToken _) => Approve(scope) with
            {
                CorrelationReference = sourceChanged ? OriginalConfirmation : "replacement-confirmation"
            });

        Assert.False(await new ResearchReleaseValidity(inventory.Object, decisions.Object, new Clock())
            .IsCurrentAsync(release, default));
    }

    [Fact]
    public async Task RevokedAdjudicationInvalidatesAnOtherwiseApprovedPublication()
    {
        var release = CreateRelease();
        var adjudication = new ResearchDecisionScope(release.SourceWatermark.PracticeId,
            ResearchDecisionOperation.AdjudicateCase, "fixture-case", "fixture-revision");
        release = release with { ReviewApprovals = [new(adjudication, OriginalConfirmation)] };
        var inventory = new Mock<IResearchInventory>();
        inventory.Setup(x => x.CaptureAsync(default)).ReturnsAsync(release.SourceWatermark);
        var decisions = new Mock<IResearchDecisionProvider>();
        decisions.Setup(x => x.ResolveAsync(It.IsAny<ResearchDecisionScope>(), default))
            .ReturnsAsync((ResearchDecisionScope scope, CancellationToken _) => Approve(scope));
        var validity = new ResearchReleaseValidity(inventory.Object, decisions.Object, new Clock());

        Assert.True(await validity.IsCurrentAsync(release, default));
        decisions.Setup(x => x.ResolveAsync(adjudication, default))
            .ReturnsAsync(Approve(adjudication) with { Status = ResearchDecisionStatus.Revoked });
        Assert.False(await validity.IsCurrentAsync(release, default));
    }

    private static ResearchPublicationForRead CreateRelease() => new(
        new(Guid.NewGuid(), new(Guid.NewGuid(), 1), new(new(2026, 4, 1), new(2026, 7, 1)), Now, []),
        new("fixture-practice", 5, 4),
        OriginalConfirmation);

    private static ResearchDecision Approve(ResearchDecisionScope scope) =>
        new(scope, ResearchDecisionStatus.Approved, "fixture", OriginalConfirmation, Now.AddMinutes(1), null);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
