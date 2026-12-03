namespace Vitarish.Clinic.Application.Research;

public sealed class ResolveStagedResearchCase(
    IResearchReviewStaging staging,
    IResearchDecisionProvider decisions,
    IResearchDecisionAudit audit,
    TimeProvider clock)
{
    public async Task<ResearchCaseAssessment> ExecuteAsync(
        ResearchInventoryWatermark watermark,
        ReviewedResearchDefinition definition,
        ResearchReportPeriod period,
        Guid patientId,
        CancellationToken cancellationToken)
    {
        var item = await staging.StageAsync(watermark, definition, period, patientId, cancellationToken);
        if (item.PatientId != patientId || item.Definition != definition.Identity ||
            item.Period != period || item.SourceWatermark != watermark)
        {
            return new(ResearchAssessmentStatus.Incomplete);
        }

        var resolution = await staging.ReadResolutionAsync(item, cancellationToken);
        if (resolution is null)
        {
            return new(ResearchAssessmentStatus.NeedsReview);
        }

        var command = resolution.Command;
        if (resolution.Reviewer.PracticeId != watermark.PracticeId ||
            command.CaseId != item.CaseId || item.Version <= 0 ||
            command.ExpectedVersion != item.Version - 1)
        {
            return new(ResearchAssessmentStatus.NeedsReview);
        }

        var scope = AdjudicateResearchCase.DecisionScope(resolution.Reviewer, item, command);
        var decision = await decisions.ResolveAsync(scope, cancellationToken);
        if (decision.Scope != scope)
        {
            return new(ResearchAssessmentStatus.NeedsReview);
        }

        await audit.RecordAsync(decision, cancellationToken);
        if (!decision.Allows(scope, clock.GetUtcNow()) || decision.CorrelationReference != resolution.DecisionReference)
        {
            return new(ResearchAssessmentStatus.NeedsReview);
        }

        var proof = new ResearchApprovalProof(scope, resolution.DecisionReference);
        return command.Choice switch
        {
            ResearchReviewChoice.Classify when command.OutcomeCell is { } cell &&
                definition.OutcomeCells.Contains(cell, StringComparer.Ordinal) => new(ResearchAssessmentStatus.Classified, cell) { ReviewApproval = proof },
            ResearchReviewChoice.Exclude when command.OutcomeCell is null => new(ResearchAssessmentStatus.Excluded) { ReviewApproval = proof },
            _ => new(ResearchAssessmentStatus.NeedsReview)
        };
    }
}
