namespace Vitarish.Clinic.Application.Research;

/// <summary>Revalidates release metadata inside a trusted practice execution scope.</summary>
public sealed class ResearchReleaseValidity(
    IResearchInventory inventory,
    IResearchDecisionProvider decisions,
    TimeProvider clock)
{
    public const string BackgroundResource = "clinic:research:validate-publication";

    public async Task<bool> IsCurrentAsync(ResearchPublicationForRead release, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var watermark = release.SourceWatermark;
        if (string.IsNullOrWhiteSpace(release.PublicationDecisionReference) ||
            watermark != await inventory.CaptureAsync(cancellationToken))
        {
            return false;
        }

        var rulesetScope = ResearchDecisionScope.ForRuleset(watermark.PracticeId, release.Report.Definition);
        var publicationScope = ResearchDecisionScope.ForPublication(
            watermark.PracticeId, release.Report.Definition, release.Report.CitationId);
        var policyScope = publicationScope with { Operation = ResearchDecisionOperation.ApproveDisclosurePolicy };

        var ruleset = await decisions.ResolveAsync(rulesetScope, cancellationToken);
        var policy = await decisions.ResolveAsync(policyScope, cancellationToken);
        var publication = await decisions.ResolveAsync(publicationScope, cancellationToken);
        foreach (var proof in release.ReviewApprovals)
        {
            if (!await proof.IsCurrentAsync(watermark.PracticeId, decisions, clock, cancellationToken))
            {
                return false;
            }
        }

        if (publication.CorrelationReference != release.PublicationDecisionReference ||
            watermark != await inventory.CaptureAsync(cancellationToken))
        {
            return false;
        }

        var now = clock.GetUtcNow();
        return ruleset.Allows(rulesetScope, now) && policy.Allows(policyScope, now) &&
            publication.Allows(publicationScope, now);
    }
}
