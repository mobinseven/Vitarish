namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchPatientEvidence(
    ResearchInventorySource Source,
    ResearchSourceReadResult.Content Content)
{
    public override string ToString() => nameof(ResearchPatientEvidence);
}

public enum ResearchAssessmentStatus
{
    Incomplete,
    Excluded,
    NeedsReview,
    Classified
}

public sealed record ResearchCaseAssessment(ResearchAssessmentStatus Status, string? OutcomeCell = null)
{
    internal ResearchApprovalProof? ReviewApproval { get; init; }
    internal ResearchReviewCase? CaseForEvidence { get; init; }
    internal IReadOnlyList<ResearchPatientEvidence> EvidenceForReview { get; init; } = [];
}

/// <summary>Evaluates one patient against the exact reviewed version over verified, cutoff-bound evidence.</summary>
public interface IResearchCaseDefinition
{
    ReviewedResearchDefinition Definition { get; }
    ResearchCaseAssessment Assess(
        ResearchReportPeriod period,
        IReadOnlyList<ResearchPatientEvidence> evidence,
        CancellationToken cancellationToken);
}

public sealed class AssessResearchPatient(
    ReadResearchSource reader,
    IResearchDecisionProvider decisions,
    IResearchDecisionAudit audit,
    TimeProvider clock)
{
    public async Task<ResearchCaseAssessment> ExecuteAsync(
        IResearchCaseDefinition rules,
        ResearchReportPeriod period,
        ResearchInventoryWatermark cutoff,
        Guid patientId,
        IReadOnlyCollection<ResearchInventorySource> sources,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (patientId == Guid.Empty || period.EndExclusive <= period.Start ||
            string.IsNullOrWhiteSpace(cutoff.PracticeId) || sources.Count == 0 ||
            sources.Any(source => source.Id == Guid.Empty || source.PatientId != patientId) ||
            sources.Select(source => (source.Kind, source.Id)).Distinct().Count() != sources.Count)
        {
            return new(ResearchAssessmentStatus.Incomplete);
        }

        var rulesetScope = ResearchDecisionScope.ForRuleset(cutoff.PracticeId, rules.Definition.Identity);
        if (!await IsApprovedAsync(rulesetScope, cancellationToken))
        {
            return new(ResearchAssessmentStatus.Incomplete);
        }

        var evidence = new List<ResearchPatientEvidence>(sources.Count);
        foreach (var source in sources.OrderBy(source => source.Kind).ThenBy(source => source.Id))
        {
            var revision = new ResearchSourceRevision(cutoff, source);
            var processingScope = revision.RetrievalScope() with { Operation = ResearchDecisionOperation.ProcessEvidence };
            if (!await IsApprovedAsync(processingScope, cancellationToken))
            {
                return new(ResearchAssessmentStatus.Incomplete);
            }

            var read = await reader.ExecuteAsync(revision, cancellationToken);
            switch (read)
            {
                case ResearchSourceReadResult.Blocked { Status: ResearchSourceReadStatus.Blank }:
                    break;
                case ResearchSourceReadResult.Content content:
                    evidence.Add(new(source, content));
                    break;
                default:
                    return new(ResearchAssessmentStatus.Incomplete);
            }
        }

        if (!await IsApprovedAsync(rulesetScope, cancellationToken))
        {
            return new(ResearchAssessmentStatus.Incomplete);
        }

        var assessment = rules.Assess(period, evidence.AsReadOnly(), cancellationToken);
        bool valid = assessment.Status switch
        {
            ResearchAssessmentStatus.Classified =>
                assessment.OutcomeCell is { } cell && rules.Definition.OutcomeCells.Contains(cell, StringComparer.Ordinal),
            ResearchAssessmentStatus.Excluded or ResearchAssessmentStatus.NeedsReview => assessment.OutcomeCell is null,
            _ => false
        };
        if (!valid)
        {
            return new(ResearchAssessmentStatus.Incomplete);
        }

        return assessment.Status == ResearchAssessmentStatus.NeedsReview
            ? assessment with { EvidenceForReview = evidence.AsReadOnly() }
            : assessment;
    }

    private async Task<bool> IsApprovedAsync(ResearchDecisionScope scope, CancellationToken cancellationToken)
    {
        var decision = await decisions.ResolveAsync(scope, cancellationToken);
        if (decision.Scope != scope)
        {
            return false;
        }

        await audit.RecordAsync(decision, cancellationToken);
        return decision.Allows(scope, clock.GetUtcNow());
    }
}
