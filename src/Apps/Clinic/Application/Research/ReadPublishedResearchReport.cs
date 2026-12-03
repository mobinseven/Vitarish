using System.Text.Json.Serialization;

namespace Vitarish.Clinic.Application.Research;

public sealed record ResearchToolReadResult(PublishedResearchReport? Report)
{
    public ResearchToolReadStatus Status => Report is null ? ResearchToolReadStatus.Withheld : ResearchToolReadStatus.Published;
}

[JsonConverter(typeof(JsonStringEnumConverter<ResearchToolReadStatus>))]
public enum ResearchToolReadStatus
{
    Withheld,
    Published
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ResearchReportOption[]))]
[JsonSerializable(typeof(ResearchToolReadResult))]
public sealed partial class ResearchToolJsonContext : JsonSerializerContext;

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
    string PublicationDecisionReference)
{
    public IReadOnlyList<ResearchApprovalProof> ReviewApprovals { get; init; } = [];
}

public sealed record ResearchReportOption(
    ResearchDefinitionVersion Definition,
    string Title,
    ResearchReportPeriod Period);

public interface IPublishedResearchReports
{
    Task<ResearchPublicationForRead?> FindByCitationAsync(
        string practiceId, Guid citationId, CancellationToken cancellationToken);

    Task<ResearchPublicationForRead?> FindLatestAsync(
        string practiceId, ResearchReportOption option, CancellationToken cancellationToken);
}

public static class ResearchPublicationPermission
{
    public const string AssistantPermission = "Research.Publications.Read";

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
    IPublishedResearchReports reports,
    IEnumerable<ResearchReportOption> options)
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

    public async Task<IReadOnlyList<ResearchReportOption>> ListAsync(CancellationToken cancellationToken)
    {
        string? practice = await access.GetAuthorizedPracticeAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(practice))
        {
            return [];
        }

        var available = new List<ResearchReportOption>();
        var latest = options.GroupBy(option => (option.Definition.DefinitionId, option.Period))
            .Select(group => group.OrderByDescending(option => option.Definition.Version).First());
        foreach (var option in latest)
        {
            if (await FindCurrentAsync(practice, option, cancellationToken) is not null)
            {
                available.Add(option);
            }
        }

        return available.AsReadOnly();
    }

    public async Task<PublishedResearchReport?> ExecuteAsync(
        Guid definitionId, ResearchReportPeriod period, CancellationToken cancellationToken)
    {
        string? practice = await access.GetAuthorizedPracticeAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(practice))
        {
            return null;
        }

        var option = options.Where(candidate => candidate.Definition.DefinitionId == definitionId &&
            candidate.Period == period).MaxBy(candidate => candidate.Definition.Version);
        return option is null ? null : await FindCurrentAsync(practice, option, cancellationToken);
    }

    private async Task<PublishedResearchReport?> FindCurrentAsync(
        string practice, ResearchReportOption option, CancellationToken cancellationToken)
    {
        var release = await reports.FindLatestAsync(practice, option, cancellationToken);
        return release is not null && release.SourceWatermark.PracticeId == practice &&
            release.Report.Definition == option.Definition && release.Report.Period == option.Period &&
            await access.IsCurrentAsync(release, cancellationToken) ? release.Report : null;
    }
}
