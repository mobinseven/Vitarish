namespace Vitarish.Clinic.Application.Research;

public interface IResearchReviewStaging
{
    /// <summary>Idempotently queues an ambiguity and returns its current case revision.</summary>
    Task<ResearchReviewCase> StageAsync(
        ResearchInventoryWatermark watermark,
        ReviewedResearchDefinition definition,
        ResearchReportPeriod period,
        Guid patientId,
        CancellationToken cancellationToken);
}
