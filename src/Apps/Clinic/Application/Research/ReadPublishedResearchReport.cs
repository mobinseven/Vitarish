namespace Vitarish.Clinic.Application.Research;

public sealed record PublishedResearchReport(
    Guid CitationId,
    ResearchDefinitionVersion Definition,
    ResearchReportPeriod Period,
    DateTimeOffset SourceCutoff,
    IReadOnlyList<ResearchComputedMeasure> Measures);

/// <summary>Only the metadata needed to authorize an immutable release leaves the ledger.</summary>
public sealed record ResearchPublicationForRead(
    PublishedResearchReport Report,
    ResearchInventoryWatermark SourceWatermark,
    string PublicationDecisionReference);

public interface IPublishedResearchReports
{
    Task<ResearchPublicationForRead?> FindByCitationAsync(
        string practiceId, Guid citationId, CancellationToken cancellationToken);
}

public static class ResearchPublicationPermission
{
    private const string ReaderRole = "ResearchPublicationReader";

    public static string ForPractice(string practiceId) => $"{practiceId}:{ReaderRole}";
}

public interface IResearchPublicationReadAccess
{
    /// <summary>Obtains a practice ID from the authenticated actor and current publication-read permission.</summary>
    Task<string?> GetAuthorizedPracticeAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Rechecks the current source watermark, ruleset decision, disclosure decision and
    /// original publication confirmation. Returns false when current validity cannot be established.
    /// </summary>
    Task<bool> IsCurrentAsync(ResearchPublicationForRead release, CancellationToken cancellationToken);
}

public sealed class ReadPublishedResearchReport(
    IResearchPublicationReadAccess access,
    IPublishedResearchReports reports)
{
    public async Task<PublishedResearchReport?> ExecuteAsync(Guid citationId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (citationId == Guid.Empty)
        {
            return null;
        }

        string? practice = await access.GetAuthorizedPracticeAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(practice))
        {
            return null;
        }

        var release = await reports.FindByCitationAsync(practice, citationId, cancellationToken);
        if (release is null ||
            release.SourceWatermark.PracticeId != practice ||
            release.Report.CitationId != citationId ||
            !await access.IsCurrentAsync(release, cancellationToken))
        {
            return null;
        }

        return release.Report;
    }
}
