namespace Vitarish.Clinic.Application.Research;

/// <summary>A source revision discovered by the trusted practice inventory.</summary>
public sealed record ResearchSourceRevision(ResearchInventoryWatermark Watermark, ResearchInventorySource Source)
{
    public ResearchDecisionScope RetrievalScope() => new(
        Watermark.PracticeId,
        ResearchDecisionOperation.RetrieveSource,
        FormattableString.Invariant($"{Source.Kind}:{Source.Id:D}:{Source.PatientId:D}"),
        FormattableString.Invariant($"{Watermark.HighestSequence}:{Watermark.CommittedCount}"));
}

public enum ResearchSourceReadStatus
{
    Unavailable,
    DecisionRequired,
    Changed,
    IntegrityFailed,
    Unsupported,
    Blank,
    Corrupt,
    TooLarge
}

public abstract record ResearchSourceReadResult
{
    private ResearchSourceReadResult() { }

    public sealed record Blocked(ResearchSourceReadStatus Status) : ResearchSourceReadResult;
    public sealed record Content(string Text, DateTimeOffset? PerformedAt = null, DateOnly? BirthDate = null) : ResearchSourceReadResult
    {
        public IReadOnlyList<string> Paragraphs { get; init; } = [];

        public override string ToString() => nameof(Content);
    }
}

public interface IResearchDecisionProvider
{
    /// <summary>Returns the current decision. Expected provider outages return unavailable.</summary>
    Task<ResearchDecision> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken);
}

public interface IResearchDecisionAudit
{
    /// <summary>Records provenance without source content. Failure prevents the operation.</summary>
    Task RecordAsync(ResearchDecision decision, CancellationToken cancellationToken);
}

public interface IResearchSourceContent
{
    /// <summary>
    /// Verifies practice, source access, current revision and integrity at the source boundary.
    /// Returns no text on a failed check or a changed revision.
    /// </summary>
    Task<ResearchSourceReadResult> ReadVerifiedAsync(
        ResearchSourceRevision source,
        CancellationToken cancellationToken);
}

public sealed class ReadResearchSource(
    IResearchDecisionProvider decisions,
    IResearchDecisionAudit audit,
    IResearchSourceContent content,
    TimeProvider timeProvider)
{
    public async Task<ResearchSourceReadResult> ExecuteAsync(
        ResearchSourceRevision source,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ResearchDecisionScope scope = source.RetrievalScope();
        ResearchDecision decision = await decisions.ResolveAsync(scope, cancellationToken);
        if (decision.Scope != scope)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unavailable);
        }

        await audit.RecordAsync(decision, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!decision.Allows(scope, timeProvider.GetUtcNow()))
        {
            var status = decision.Status == ResearchDecisionStatus.Unavailable
                ? ResearchSourceReadStatus.Unavailable
                : ResearchSourceReadStatus.DecisionRequired;
            return new ResearchSourceReadResult.Blocked(status);
        }

        return await content.ReadVerifiedAsync(source, cancellationToken);
    }
}
