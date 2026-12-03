using Microsoft.EntityFrameworkCore;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchBackfillStore(ClinicDbContext db, IRequestContext context) : IResearchBackfillStore
{
    public async Task<ResearchBackfillCheckpoint?> LoadAsync(
        Guid generationId, ResearchSourceKind kind, CancellationToken cancellationToken)
    {
        string practiceId = RequirePractice();
        var row = await db.ResearchBackfillCheckpoints.AsNoTracking().SingleOrDefaultAsync(
            row => row.PracticeId == practiceId && row.GenerationId == generationId && row.Kind == kind,
            cancellationToken);
        return row?.ToCheckpoint();
    }

    public async Task<ResearchBackfillCheckpoint> StartAsync(
        Guid generationId, ResearchBackfillCursor initial, CancellationToken cancellationToken)
    {
        string practiceId = RequirePractice();
        if (initial.Watermark.PracticeId != practiceId)
        {
            throw new UnauthorizedAccessException();
        }

        if (generationId == Guid.Empty || initial.AfterId is not null || !Enum.IsDefined(initial.Kind))
        {
            throw new ArgumentException(nameof(initial));
        }

        var row = new ResearchBackfillCheckpointRow
        {
            PracticeId = practiceId,
            GenerationId = generationId,
            Kind = initial.Kind,
            HighestSequence = initial.Watermark.HighestSequence,
            CommittedCount = initial.Watermark.CommittedCount
        };
        db.ResearchBackfillCheckpoints.Add(row);
        await db.SaveChangesAsync(cancellationToken);
        return row.ToCheckpoint();
    }

    public async Task<ResearchBackfillCheckpoint> CommitPageAsync(
        ResearchBackfillCheckpoint previous,
        ResearchBackfillCursor next,
        IReadOnlyList<ResearchInventorySource> page,
        CancellationToken cancellationToken)
    {
        string practiceId = RequirePractice();
        if (previous.Cursor.Watermark.PracticeId != practiceId || next.Watermark.PracticeId != practiceId)
        {
            throw new UnauthorizedAccessException();
        }

        if (next.Watermark != previous.Cursor.Watermark || next.Kind != previous.Cursor.Kind ||
            page.Count == 0 || next.AfterId != page[^1].Id)
        {
            throw new ArgumentException(nameof(next));
        }

        Guid lastId = previous.Cursor.AfterId ?? Guid.Empty;
        foreach (ResearchInventorySource source in page)
        {
            if (source.Kind != next.Kind || source.Id.CompareTo(lastId) <= 0 || source.PatientId == Guid.Empty)
            {
                throw new ArgumentException(nameof(page));
            }

            lastId = source.Id;
        }

        var row = await db.ResearchBackfillCheckpoints.SingleAsync(
            row => row.PracticeId == practiceId && row.GenerationId == previous.GenerationId && row.Kind == next.Kind,
            cancellationToken);
        if (row.ToCheckpoint() != previous)
        {
            throw new DbUpdateConcurrencyException();
        }

        row.AfterId = next.AfterId;
        row.Version = checked(row.Version + 1);
        db.ResearchBackfillSources.AddRange(page.Select(source => new ResearchBackfillSourceRow
        {
            PracticeId = practiceId,
            GenerationId = previous.GenerationId,
            Kind = source.Kind,
            SourceId = source.Id,
            PatientId = source.PatientId
        }));

        await db.SaveChangesAsync(cancellationToken);
        return row.ToCheckpoint();
    }

    public async Task<IReadOnlyList<ResearchInventorySource>> ReadPageAsync(
        Guid generationId, ResearchSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken)
    {
        string practice = RequirePractice();
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 1000);

        var sources = db.ResearchBackfillSources.AsNoTracking().Where(row =>
            row.PracticeId == practice && row.GenerationId == generationId && row.Kind == kind);
        if (afterId is { } cursor)
        {
            sources = sources.Where(row => row.SourceId.CompareTo(cursor) > 0);
        }

        return await sources.OrderBy(row => row.SourceId).Take(pageSize)
            .Select(row => new ResearchInventorySource(row.Kind, row.SourceId, row.PatientId))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ResearchInventorySource>> ReadPatientSourcesAsync(
        Guid generationId, IReadOnlyCollection<Guid> patientIds, CancellationToken cancellationToken)
    {
        string practice = RequirePractice();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(patientIds.Count, 1000);
        return await db.ResearchBackfillSources.AsNoTracking()
            .Where(row => row.PracticeId == practice && row.GenerationId == generationId &&
                patientIds.Contains(row.PatientId))
            .Select(row => new ResearchInventorySource(row.Kind, row.SourceId, row.PatientId))
            .ToArrayAsync(cancellationToken);
    }

    private string RequirePractice()
    {
        if (context.Authority != TenantBackgroundExecutor.BackgroundAuthority || context.User is not null ||
            context.UserId is not null || string.IsNullOrWhiteSpace(context.TenantId))
        {
            throw new UnauthorizedAccessException();
        }

        return context.TenantId;
    }
}
