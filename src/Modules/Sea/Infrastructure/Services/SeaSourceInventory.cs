using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Sea.Infrastructure.Services;

[RegisterScoped]
internal sealed class SeaSourceInventory(SeaDbContext db, IRequestContext context) : ISeaSourceInventory
{
    private const int MaximumPageSize = 1000;
    private const int MaximumAttachmentManifestCharacters = 1024 * 1024;

    public async Task<IReadOnlyList<SeaSourceLocator>> ReadSourcesAsync(
        SeaSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken)
    {
        string tenantId = RequireBackgroundTenant();
        ValidatePageSize(pageSize);

        var sources = kind switch
        {
            SeaSourceKind.Project => Projects(tenantId).Select(project => new { project.Id, ProjectId = project.Id }),
            SeaSourceKind.Procedure => Procedures(tenantId).Select(procedure =>
                new { procedure.Id, procedure.ProjectId }),
            SeaSourceKind.Event => Events(tenantId).Select(item => new { item.Id, item.ProjectId }),
            SeaSourceKind.Attachment => Attachments(tenantId).Select(item => new { item.Attachment.Id, item.ProjectId }),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        if (afterId is { } cursor)
        {
            sources = sources.Where(source => source.Id.CompareTo(cursor) > 0);
        }

        // Include unverified attachments in discovery. The content boundary will account for their coverage gap.
        return await sources.OrderBy(source => source.Id).Take(pageSize)
            .Select(source => new SeaSourceLocator(kind, source.Id, source.ProjectId))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<SeaSourceBody?> ReadApprovedSourceAsync(
        SeaSourceLocator source, SeaSourceJournalWatermark revision, CancellationToken cancellationToken)
    {
        string tenantId = RequireBackgroundTenant();
        if (revision.TenantId != tenantId)
        {
            throw new UnauthorizedAccessException();
        }

        var changes = db.SourceChanges.Where(change => change.TenantId == tenantId);
        // Check the count and sequence in the same statement snapshot as the content projection.
        // A late commit below the highest sequence changes the count.
        return source.Kind switch
        {
            SeaSourceKind.Project when source.Id == source.ProjectId => await Projects(tenantId)
                .Where(project => project.Id == source.Id &&
                    changes.LongCount() == revision.CommittedCount &&
                    (changes.Max(change => (long?)change.Sequence) ?? 0) == revision.HighestSequence)
                .Select(project => new SeaSourceBody.ProjectMetadata(project.Metadata))
                .SingleOrDefaultAsync(cancellationToken),
            SeaSourceKind.Event => await Events(tenantId)
                .Where(item => item.Id == source.Id && item.ProjectId == source.ProjectId &&
                    changes.LongCount() == revision.CommittedCount &&
                    (changes.Max(change => (long?)change.Sequence) ?? 0) == revision.HighestSequence)
                .Select(item => new SeaSourceBody.EventDescription(item.ProcedureId, item.Description))
                .SingleOrDefaultAsync(cancellationToken),
            SeaSourceKind.Attachment => await ReadAttachmentAsync(source, revision, changes, cancellationToken),
            _ => null
        };
    }

    private async Task<SeaSourceBody?> ReadAttachmentAsync(
        SeaSourceLocator source, SeaSourceJournalWatermark revision, IQueryable<SeaSourceChange> changes,
        CancellationToken cancellationToken)
    {
        var matches = Attachments(revision.TenantId)
            .Where(item => item.Attachment.Id == source.Id && item.ProjectId == source.ProjectId &&
                changes.LongCount() == revision.CommittedCount &&
                (changes.Max(change => (long?)change.Sequence) ?? 0) == revision.HighestSequence);

        var metadata = await matches.Select(item => new
        {
            TooLarge = item.Attachment.Content.Length > MaximumAttachmentManifestCharacters ||
                (item.Attachment.ContentThumbnail ?? string.Empty).Length > MaximumAttachmentManifestCharacters,
            Integrity = db.AttachmentIntegrityRecords.Any(record => record.TenantId == revision.TenantId &&
                record.AttachmentId == item.Attachment.Id && record.State == AttachmentIntegrityState.Verified &&
                record.ProjectionVersion == AttachmentIntegrityProjection.Version)
        }).SingleOrDefaultAsync(cancellationToken);

        if (metadata is null)
        {
            return null;
        }

        if (!metadata.Integrity || metadata.TooLarge)
        {
            return new SeaSourceBody.UnreadableAttachment(metadata.Integrity
                ? SeaAttachmentReadFailure.TooLarge
                : SeaAttachmentReadFailure.Integrity);
        }

        var verified = await (
            from item in matches
            join record in db.AttachmentIntegrityRecords.AsNoTracking() on item.Attachment.Id equals record.AttachmentId
            where record.TenantId == revision.TenantId && record.State == AttachmentIntegrityState.Verified &&
                record.ProjectionVersion == AttachmentIntegrityProjection.Version &&
                item.Attachment.Content.Length <= MaximumAttachmentManifestCharacters &&
                (item.Attachment.ContentThumbnail ?? string.Empty).Length <= MaximumAttachmentManifestCharacters
            select new { item.Attachment, record.Digest }).SingleOrDefaultAsync(cancellationToken);

        if (verified is null)
        {
            return null;
        }

        Attachment attachment = verified.Attachment;
        if (!string.Equals(AttachmentIntegrityProjection.ComputeDigest(attachment), verified.Digest, StringComparison.Ordinal))
        {
            return new SeaSourceBody.UnreadableAttachment(SeaAttachmentReadFailure.Integrity);
        }

        return attachment.Kind switch
        {
            AttachmentKind.Text => new SeaSourceBody.InlineAttachment(attachment.Content, attachment.ContentType),
            AttachmentKind.File when Guid.TryParse(attachment.Content, out Guid fileId) && fileId != Guid.Empty =>
                new SeaSourceBody.StoredAttachment(fileId, attachment.ContentType),
            _ => new SeaSourceBody.UnreadableAttachment(SeaAttachmentReadFailure.Corrupt)
        };
    }

    private sealed class AttachedSource
    {
        public required Attachment Attachment { get; init; }
        public required Guid ProjectId { get; init; }
    }

    private IQueryable<AttachedSource> Attachments(string tenantId) =>
        from attachment in db.Attachments.IgnoreQueryFilters().AsNoTracking()
        where EF.Property<string>(attachment, SeaDbContext.TenantIdPropertyName) == tenantId &&
            attachment.DeletedAt == null
        join item in Events(tenantId) on attachment.EventId equals item.Id
        select new AttachedSource { Attachment = attachment, ProjectId = item.ProjectId };

    private IQueryable<Project> Projects(string tenantId) =>
        db.Projects.AsNoTracking().Where(project => !project.Template && project.DeletedAt == null &&
            EF.Property<string>(project, SeaDbContext.TenantIdPropertyName) == tenantId);

    private IQueryable<Procedure> Procedures(string tenantId) =>
        from procedure in db.Procedures.AsNoTracking()
        join project in Projects(tenantId) on procedure.ProjectId equals project.Id
        where procedure.DeletedAt == null &&
            EF.Property<string>(procedure, SeaDbContext.TenantIdPropertyName) == tenantId
        select procedure;

    private IQueryable<Event> Events(string tenantId) =>
        from item in db.Events.AsNoTracking()
        join procedure in Procedures(tenantId) on new { Id = item.ProcedureId, item.ProjectId }
            equals new { procedure.Id, procedure.ProjectId }
        where item.DeletedAt == null &&
            EF.Property<string>(item, SeaDbContext.TenantIdPropertyName) == tenantId
        select item;

    public async Task<SeaSourceJournalWatermark> ReadWatermarkAsync(CancellationToken cancellationToken)
    {
        string tenantId = RequireBackgroundTenant();
        return await db.SourceChanges
            .GroupBy(change => change.TenantId)
            .Where(group => group.Key == tenantId)
            .Select(group => new SeaSourceJournalWatermark(group.Key, group.Max(change => change.Sequence), group.LongCount()))
            .SingleOrDefaultAsync(cancellationToken) ?? new SeaSourceJournalWatermark(tenantId, 0, 0);
    }

    public async Task<IReadOnlyList<SeaSourceJournalEntry>> ReadChangesAsync(
        long afterSequence, SeaSourceJournalWatermark watermark, int pageSize, CancellationToken cancellationToken)
    {
        string tenantId = RequireBackgroundTenant();
        ValidatePageSize(pageSize);
        if (watermark.TenantId != tenantId)
        {
            throw new UnauthorizedAccessException();
        }

        ArgumentOutOfRangeException.ThrowIfNegative(afterSequence);
        ArgumentOutOfRangeException.ThrowIfLessThan(watermark.HighestSequence, afterSequence);

        return await db.SourceChanges
            .Where(change => change.TenantId == tenantId &&
                change.Sequence > afterSequence && change.Sequence <= watermark.HighestSequence)
            .OrderBy(change => change.Sequence)
            .Take(pageSize)
            .Select(change => new SeaSourceJournalEntry(change.Sequence, change.SourceKind, change.SourceId, change.Removed))
            .ToArrayAsync(cancellationToken);
    }

    private string RequireBackgroundTenant()
    {
        if (context.Authority != TenantBackgroundExecutor.BackgroundAuthority ||
            context.User is not null ||
            context.UserId is not null ||
            string.IsNullOrWhiteSpace(context.TenantId))
        {
            throw new UnauthorizedAccessException();
        }

        return context.TenantId;
    }

    private static void ValidatePageSize(int pageSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, MaximumPageSize);
    }
}
