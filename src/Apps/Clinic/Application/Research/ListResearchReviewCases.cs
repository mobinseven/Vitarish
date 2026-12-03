namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchReviewPage(IReadOnlyList<ResearchReviewCase> Cases, Guid? NextAfter);

public sealed class ListResearchReviewCases(IResearchReviewAccess access, IResearchReviewQueue queue)
{
    internal const int PageSize = 50;

    public async Task<ResearchReviewPage?> ExecuteAsync(Guid? after, CancellationToken cancellationToken)
    {
        if (after == Guid.Empty || await access.GetReviewerAsync(cancellationToken) is not { } reviewer ||
            await access.GetCurrentWatermarkAsync(reviewer, cancellationToken) is not { } watermark ||
            watermark.PracticeId != reviewer.PracticeId)
        {
            return null;
        }

        var visible = new List<ResearchReviewCase>();
        var cursor = after;
        while (visible.Count <= PageSize)
        {
            var pending = await queue.ListOpenAsync(watermark, cursor, PageSize, cancellationToken);
            foreach (var item in pending)
            {
                if (item.SourceWatermark == watermark &&
                    await access.MayOpenPatientAsync(reviewer, item.PatientId, cancellationToken))
                {
                    visible.Add(item);
                }
            }

            if (pending.Count < PageSize)
            {
                break;
            }

            cursor = pending[^1].CaseId;
        }

        return await access.IsCurrentAsync(watermark, cancellationToken)
            ? new ResearchReviewPage(visible.Take(PageSize).ToArray(),
                visible.Count > PageSize ? visible[PageSize - 1].CaseId : null)
            : null;
    }
}
