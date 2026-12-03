namespace Vitarish.Clinic.Application.Research;

/// <summary>Runs the resumable inventory stage in a trusted practice worker scope.</summary>
public sealed class RunResearchBackfill(IResearchInventory inventory, StageResearchInventory staging)
{
    public const string BackgroundResource = "clinic:research:backfill";

    public async Task<ResearchInventoryReplayStatus> ExecuteAsync(
        Guid generationId, CancellationToken cancellationToken)
    {
        ResearchInventoryWatermark watermark = await inventory.CaptureAsync(cancellationToken);
        return await staging.ExecuteAsync(generationId, watermark, cancellationToken);
    }
}
