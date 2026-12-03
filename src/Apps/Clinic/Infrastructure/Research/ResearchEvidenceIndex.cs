using System.Globalization;
using System.Text.Json;
using Vitarish.Clinic.Application.Research;
using Vitarish.Knowledge.Application.Abstractions;
using Vitarish.Knowledge.Domain.Models;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchEvidenceIndex(
    IRestrictedSearchIndex index, IKnowledgeChunker chunker) : IResearchEvidenceIndex
{
    internal const string Name = SearchIndexName.RestrictedPrefix + "clinic.research.evidence";
    private const string CaseField = "caseId";
    private const string CutoffField = "cutoff";
    private const string SourceIdField = "sourceId";
    private const string SourceKindField = "sourceKind";
    private const string PassageField = "passage";
    private const string DocumentType = "research-evidence";
    private const int MaximumResults = 25;

    public async Task IndexAsync(
        ResearchReviewCase item, IReadOnlyList<ResearchPatientEvidence> evidence, CancellationToken cancellationToken)
    {
        string cutoff = Cutoff(item.SourceWatermark);
        var documents = new List<SearchDocument>();
        foreach (var verified in evidence)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (verified.Source.PatientId != item.PatientId)
            {
                throw new UnauthorizedAccessException();
            }

            if (string.IsNullOrWhiteSpace(verified.Content.Text))
            {
                continue;
            }

            var source = verified.Source;
            var document = new KnowledgeDocument
            {
                CorpusId = item.CaseId,
                SourceId = source.Id,
                TenantId = item.SourceWatermark.PracticeId,
                Title = source.Kind.ToString(),
                Text = verified.Content.Text
            };
            var chunks = verified.Content.Paragraphs.Count == 0
                ? chunker.Chunk(document).Select(chunk => (Passage: chunk.Order, chunk.Text))
                : verified.Content.Paragraphs.Select((paragraph, ordinal) => (Passage: ordinal, Text: paragraph))
                    .Where(paragraph => !string.IsNullOrWhiteSpace(paragraph.Text));
            foreach (var chunk in chunks)
            {
                documents.Add(new SearchDocument
                {
                    Id = FormattableString.Invariant($"{item.CaseId:N}:{cutoff}:{source.Kind}:{source.Id:N}:{chunk.Passage}"),
                    TenantId = document.TenantId,
                    Title = document.Title,
                    Type = DocumentType,
                    Body = chunk.Text,
                    Metadata = new Dictionary<string, object?>
                    {
                        [CaseField] = item.CaseId.ToString("N"),
                        [CutoffField] = cutoff,
                        [SourceIdField] = source.Id.ToString("N"),
                        [SourceKindField] = source.Kind.ToString(),
                        [PassageField] = chunk.Passage.ToString(CultureInfo.InvariantCulture)
                    }
                });
            }
        }

        if (documents.Count > 0)
        {
            await index.IndexAsync(Name, documents, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<ResearchEvidenceLocation>> FindAsync(
        ResearchReviewCase item, string query, CancellationToken cancellationToken)
    {
        string caseId = item.CaseId.ToString("N");
        string cutoff = Cutoff(item.SourceWatermark);
        var result = await index.SearchAsync(Name, query, new SearchOptions
        {
            TenantId = item.SourceWatermark.PracticeId,
            Limit = MaximumResults,
            Type = DocumentType,
            MetadataFilters = new Dictionary<string, string> { [CaseField] = caseId, [CutoffField] = cutoff }
        }, cancellationToken);

        var matches = new List<ResearchEvidenceLocation>();
        foreach (var document in result.Items)
        {
            if (document.TenantId != item.SourceWatermark.PracticeId || document.Type != DocumentType ||
                Metadata(document, CaseField) != caseId || Metadata(document, CutoffField) != cutoff ||
                !Guid.TryParseExact(Metadata(document, SourceIdField), "N", out var sourceId) || sourceId == Guid.Empty ||
                !Enum.TryParse<ResearchSourceKind>(Metadata(document, SourceKindField), out var kind) || !Enum.IsDefined(kind) ||
                !int.TryParse(Metadata(document, PassageField), NumberStyles.None, CultureInfo.InvariantCulture, out int passage))
            {
                throw new InvalidOperationException("The private evidence index returned an invalid source location.");
            }

            matches.Add(new(kind, sourceId, passage));
        }

        return matches.AsReadOnly();
    }

    private static string Cutoff(ResearchInventoryWatermark watermark) =>
        FormattableString.Invariant($"{watermark.HighestSequence}:{watermark.CommittedCount}");

    private static string? Metadata(SearchDocument document, string key) =>
        document.Metadata.GetValueOrDefault(key) switch
        {
            string value => value,
            JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
            _ => null
        };
}

internal sealed class ResearchEvidenceIndexAccess(IRequestContext request, IResearchReviewAccess reviewers)
    : IRestrictedSearchIndexAccess
{
    public string IndexName => ResearchEvidenceIndex.Name;

    public async Task<bool> IsAllowedAsync(
        string tenantId, RestrictedSearchOperation operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.TenantId != tenantId)
        {
            return false;
        }

        return operation switch
        {
            RestrictedSearchOperation.Read => (await reviewers.GetReviewerAsync(cancellationToken))?.PracticeId == tenantId,
            RestrictedSearchOperation.Write => request.Authority == TenantBackgroundExecutor.BackgroundAuthority &&
                request.ResourceId == RunResearchBackfill.BackgroundResource && request.User is null && request.UserId is null,
            _ => false
        };
    }
}
