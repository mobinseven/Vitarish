namespace Vitarish.Clinic.Application.Research;

public enum ResearchPublicationOutcome
{
    Unavailable,
    Incomplete,
    Withheld,
    Superseded,
    Published
}

/// <summary>Immutable assessment prepared by the practice-scoped classification workflow.</summary>
public sealed record ResearchPublicationCandidate(
    Guid RevisionId,
    ReviewedResearchDefinition Definition,
    ResearchReportPeriod Period,
    ResearchInventoryWatermark SourceWatermark,
    DateTimeOffset SourceCutoff,
    DateTimeOffset PeriodClosedAt,
    bool HasCompleteCoverage,
    IReadOnlyCollection<ResearchContribution> Contributions)
{
    public IReadOnlyList<ResearchApprovalProof> ReviewApprovals { get; init; } = [];

    public override string ToString() => nameof(ResearchPublicationCandidate);
}

public sealed record ResearchPublicationHistory(
    long Version,
    IReadOnlyCollection<IReadOnlyCollection<ResearchContribution>> ComparableReleases);

public interface IResearchPublicationLedger
{
    /// <summary>
    /// Loads complete disclosure history for the practice, including revoked and superseded
    /// releases. Returns null when comparability or completeness cannot be established.
    /// </summary>
    Task<ResearchPublicationHistory?> ReadHistoryAsync(
        ResearchPublicationCandidate candidate, CancellationToken cancellationToken);

    /// <summary>
    /// Commits the immutable release and restricted contributions atomically if history is
    /// still current. Duplicate revision commits are successful only for the same release.
    /// Published reads must recheck the current source watermark.
    /// </summary>
    Task<bool> TryPublishAsync(
        ResearchPublicationCandidate candidate,
        long expectedHistoryVersion,
        IReadOnlyList<ResearchComputedMeasure> measures,
        ResearchDecision publicationDecision,
        CancellationToken cancellationToken);
}

public sealed class PublishResearchReport(
    IResearchDecisionProvider decisions,
    IResearchDecisionAudit audit,
    IResearchInventory inventory,
    IResearchPublicationLedger ledger,
    TimeProvider timeProvider)
{
    public async Task<ResearchPublicationOutcome> ExecuteAsync(
        ResearchPublicationCandidate candidate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (candidate.RevisionId == Guid.Empty ||
            candidate.Period.EndExclusive <= candidate.Period.Start ||
            string.IsNullOrWhiteSpace(candidate.SourceWatermark.PracticeId) ||
            candidate.Definition.EvidenceMaturity < TimeSpan.Zero)
        {
            return ResearchPublicationOutcome.Unavailable;
        }

        if (!candidate.HasCompleteCoverage ||
            candidate.SourceCutoff - candidate.PeriodClosedAt < candidate.Definition.EvidenceMaturity ||
            candidate.SourceCutoff > timeProvider.GetUtcNow())
        {
            return ResearchPublicationOutcome.Incomplete;
        }

        if (candidate.SourceWatermark != await inventory.CaptureAsync(cancellationToken))
        {
            return ResearchPublicationOutcome.Superseded;
        }

        var ruleset = candidate.Definition.Identity;
        var practiceId = candidate.SourceWatermark.PracticeId;
        var rulesetScope = ResearchDecisionScope.ForRuleset(practiceId, ruleset);
        ResearchDecision? rulesetDecision = await ResolveAsync(rulesetScope, cancellationToken);
        var publicationScope = ResearchDecisionScope.ForPublication(practiceId, ruleset, candidate.RevisionId);
        if (rulesetDecision is null)
        {
            return ResearchPublicationOutcome.Unavailable;
        }

        ResearchDecision? policyDecision = await ResolveAsync(
            publicationScope with { Operation = ResearchDecisionOperation.ApproveDisclosurePolicy },
            cancellationToken);
        ResearchDecision? publicationDecision = await ResolveAsync(publicationScope, cancellationToken);
        if (policyDecision is null || publicationDecision is null)
        {
            return ResearchPublicationOutcome.Unavailable;
        }

        var history = await ledger.ReadHistoryAsync(candidate, cancellationToken);
        if (history is null)
        {
            return ResearchPublicationOutcome.Unavailable;
        }

        var measures = ResearchDisclosure.Evaluate(candidate.Definition, candidate.Contributions, history.ComparableReleases);
        if (measures is null)
        {
            return ResearchPublicationOutcome.Withheld;
        }

        if (candidate.SourceWatermark != await inventory.CaptureAsync(cancellationToken))
        {
            return ResearchPublicationOutcome.Superseded;
        }

        foreach (var proof in candidate.ReviewApprovals)
        {
            if (!await proof.IsCurrentAsync(practiceId, decisions, timeProvider, cancellationToken))
            {
                return ResearchPublicationOutcome.Unavailable;
            }
        }

        var now = timeProvider.GetUtcNow();
        if (!rulesetDecision.Allows(rulesetScope, now) ||
            !policyDecision.Allows(publicationScope with { Operation = ResearchDecisionOperation.ApproveDisclosurePolicy }, now) ||
            !publicationDecision.Allows(publicationScope, now))
        {
            return ResearchPublicationOutcome.Unavailable;
        }

        return await ledger.TryPublishAsync(candidate, history.Version, measures, publicationDecision, cancellationToken)
            ? ResearchPublicationOutcome.Published
            : ResearchPublicationOutcome.Superseded;
    }

    private async Task<ResearchDecision?> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken)
    {
        var decision = await decisions.ResolveAsync(scope, cancellationToken);
        if (decision.Scope != scope)
        {
            return null;
        }

        await audit.RecordAsync(decision, cancellationToken);
        return decision.Allows(scope, timeProvider.GetUtcNow()) ? decision : null;
    }
}
