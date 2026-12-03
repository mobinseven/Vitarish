namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchEvidenceLocation(ResearchSourceKind SourceKind, Guid SourceId, int Passage);

public interface IResearchEvidenceIndex
{
    Task IndexAsync(ResearchReviewCase item, IReadOnlyList<ResearchPatientEvidence> evidence, CancellationToken cancellationToken);
    Task<IReadOnlyList<ResearchEvidenceLocation>> FindAsync(ResearchReviewCase item, string query, CancellationToken cancellationToken);
}

public sealed class SearchResearchCaseEvidence(
    IResearchReviewAccess access, IResearchReviewQueue queue, IResearchEvidenceIndex index)
{
    public const int MaximumQueryLength = 256;

    public async Task<IReadOnlyList<ResearchEvidenceLocation>?> ExecuteAsync(
        Guid caseId, string query, CancellationToken cancellationToken)
    {
        if (caseId == Guid.Empty || string.IsNullOrWhiteSpace(query) || query.Length > MaximumQueryLength ||
            await access.GetReviewerAsync(cancellationToken) is not { } reviewer)
        {
            return null;
        }

        var item = await queue.FindAsync(reviewer.PracticeId, caseId, cancellationToken);
        if (item is null || item.CaseId != caseId || item.SourceWatermark.PracticeId != reviewer.PracticeId ||
            !await access.MayOpenPatientAsync(reviewer, item.PatientId, cancellationToken) ||
            !await access.IsCurrentAsync(item.SourceWatermark, cancellationToken))
        {
            return null;
        }

        var matches = await index.FindAsync(item, query.Trim(), cancellationToken);
        return await access.MayOpenPatientAsync(reviewer, item.PatientId, cancellationToken) &&
            await access.IsCurrentAsync(item.SourceWatermark, cancellationToken) ? matches : null;
    }
}
