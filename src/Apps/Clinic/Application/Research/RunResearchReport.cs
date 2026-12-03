namespace Vitarish.Clinic.Application.Research;

/// <summary>Builds the entire reviewed cohort at one reconciled source watermark.</summary>
public sealed class RunResearchReport(
    IResearchInventory inventory,
    IResearchBackfillStore backfill,
    StageResearchInventory staging,
    AssessResearchPatient assessment,
    ResolveStagedResearchCase review,
    IResearchEvidenceIndex evidenceIndex,
    PublishResearchReport publication)
{
    private const int ChartPageSize = 100;

    public async Task<ResearchPublicationOutcome> ExecuteAsync(
        Guid generationId,
        Guid reportRevisionId,
        IResearchCaseDefinition rules,
        ResearchReportPeriod period,
        DateTimeOffset periodClosedAt,
        DateTimeOffset sourceCutoff,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (generationId == Guid.Empty || reportRevisionId == Guid.Empty || period.EndExclusive <= period.Start)
        {
            return ResearchPublicationOutcome.Unavailable;
        }

        var watermark = await inventory.CaptureAsync(cancellationToken);
        if (await staging.ExecuteAsync(generationId, watermark, cancellationToken) != ResearchInventoryReplayStatus.Current)
        {
            return ResearchPublicationOutcome.Superseded;
        }

        var contributions = new List<ResearchContribution>();
        var reviewApprovals = new List<ResearchApprovalProof>();
        bool complete = true;
        Guid? afterId = null;
        while (true)
        {
            var charts = await backfill.ReadPageAsync(
                generationId, ResearchSourceKind.Chart, afterId, ChartPageSize, cancellationToken);
            if (charts.Count == 0)
            {
                break;
            }

            var previousId = afterId ?? Guid.Empty;
            foreach (var chart in charts)
            {
                if (chart.Kind != ResearchSourceKind.Chart || chart.Id != chart.PatientId ||
                    chart.Id.CompareTo(previousId) <= 0)
                {
                    return ResearchPublicationOutcome.Incomplete;
                }

                previousId = chart.Id;
            }

            var patientIds = charts.Select(chart => chart.PatientId).ToArray();
            var sources = await backfill.ReadPatientSourcesAsync(generationId, patientIds, cancellationToken);
            // Procedures supply event lineage. They do not carry research text.
            var evidenceByPatient = sources.Where(source => source.Kind != ResearchSourceKind.Procedure)
                .ToLookup(source => source.PatientId);
            foreach (var chart in charts)
            {
                var patientEvidence = evidenceByPatient[chart.PatientId].ToArray();
                if (!patientEvidence.Contains(chart))
                {
                    return ResearchPublicationOutcome.Incomplete;
                }

                var result = await assessment.ExecuteAsync(
                    rules, period, watermark, chart.PatientId, patientEvidence, cancellationToken);
                if (result.Status == ResearchAssessmentStatus.NeedsReview)
                {
                    var verifiedEvidence = result.EvidenceForReview;
                    result = await review.ExecuteAsync(watermark, rules.Definition, period, chart.PatientId, cancellationToken);
                    if (result.CaseForEvidence is { } reviewCase)
                    {
                        if (await inventory.CaptureAsync(cancellationToken) != watermark)
                        {
                            return ResearchPublicationOutcome.Superseded;
                        }

                        await evidenceIndex.IndexAsync(reviewCase, verifiedEvidence, cancellationToken);
                    }
                    if (result.ReviewApproval is { } approval)
                    {
                        reviewApprovals.Add(approval);
                    }
                }

                switch (result.Status)
                {
                    case ResearchAssessmentStatus.Classified:
                        contributions.Add(new(chart.PatientId, result.OutcomeCell!));
                        break;
                    case ResearchAssessmentStatus.Excluded:
                        break;
                    default:
                        complete = false;
                        break;
                }
            }

            afterId = charts[^1].Id;
        }

        return await publication.ExecuteAsync(
            new ResearchPublicationCandidate(reportRevisionId, rules.Definition, period, watermark, sourceCutoff,
                periodClosedAt, complete, contributions) { ReviewApprovals = reviewApprovals.AsReadOnly() },
            cancellationToken);
    }
}
