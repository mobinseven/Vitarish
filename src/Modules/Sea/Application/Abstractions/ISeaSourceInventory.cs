namespace Vitarish.Sea.Application.Abstractions;

public enum SeaSourceKind
{
    Project = 1,
    Procedure = 2,
    Event = 3,
    Attachment = 4,
    AttachmentIntegrity = 5
}

public sealed record SeaSourceLocator(SeaSourceKind Kind, Guid Id, Guid ProjectId);
public sealed record SeaSourceJournalEntry(long Sequence, SeaSourceKind Kind, Guid SourceId, bool Removed);

/// <summary>Both values describe the same database statement snapshot.</summary>
public sealed record SeaSourceJournalWatermark(string TenantId, long HighestSequence, long CommittedCount);

public enum SeaAttachmentReadFailure
{
    Integrity,
    Corrupt,
    TooLarge
}

public abstract record SeaSourceBody
{
    private SeaSourceBody() { }

    public sealed record ProjectMetadata(Dictionary<string, object?> Metadata) : SeaSourceBody
    {
        public override string ToString() => nameof(ProjectMetadata);
    }

    public sealed record InlineAttachment(string Text, string ContentType) : SeaSourceBody
    {
        public override string ToString() => nameof(InlineAttachment);
    }

    public sealed record StoredAttachment(Guid FileId, string ContentType) : SeaSourceBody
    {
        public override string ToString() => nameof(StoredAttachment);
    }

    public sealed record UnreadableAttachment(SeaAttachmentReadFailure Failure) : SeaSourceBody;

    public sealed record EventDescription(Guid ProcedureId, string Description) : SeaSourceBody
    {
        public override string ToString() => nameof(EventDescription);
    }
}

/// <summary>Source inventory for trusted tenant background work.</summary>
public interface ISeaSourceInventory
{
    Task<IReadOnlyList<SeaSourceLocator>> ReadSourcesAsync(
        SeaSourceKind kind, Guid? afterId, int pageSize, CancellationToken cancellationToken);

    /// <summary>Opens an approved source only when ownership and the captured revision still match.</summary>
    Task<SeaSourceBody?> ReadApprovedSourceAsync(
        SeaSourceLocator source, SeaSourceJournalWatermark revision, CancellationToken cancellationToken);

    Task<SeaSourceJournalWatermark> ReadWatermarkAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Pages a captured watermark by sequence. The caller must reconcile the committed count
    /// before accepting completion because a transaction can commit below a previously observed sequence.
    /// </summary>
    Task<IReadOnlyList<SeaSourceJournalEntry>> ReadChangesAsync(
        long afterSequence, SeaSourceJournalWatermark watermark, int pageSize, CancellationToken cancellationToken);
}
