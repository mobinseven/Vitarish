using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using MediatR;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.PracticeData;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Medical.Application.Queries.Prescriptions;
using Vitarish.Medical.Domain.Enums.Prescriptions;
using Vitarish.Sea.Application.Search;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;

namespace Vitarish.Clinic.Infrastructure.Assistant.Capabilities.PracticeData;

/// <summary>
/// Questions across all of the practice's patients, for the practice owner (practice ADR-0002). Prescription figures
/// come from Medical's issued prescriptions. Note excerpts come from Search, which serves only the notes the
/// signed-in user may open (Search ADR-0001).
/// </summary>
public sealed class PracticeDataAgentCapability(IEnumerable<IPracticeDataAgentTool> tools) : AssistantCapability([.. tools])
{
    public override string Name => PracticeDataAssistant.CapabilityName;
    public override string Description => "Answer questions across all of the practice's patients from issued prescriptions and clinical notes.";
    public override IReadOnlySet<string> RequiredPermissions { get; } = new HashSet<string>(StringComparer.Ordinal);
    public override bool IsAvailable(AssistantContext context) =>
        context.SubjectKind == AssistantSubjects.PracticeKind && AssistantOperationsScope.IsAuthorizedRole(context.Role);
    public override string GetInstructions() =>
        $"Use {PracticeDataAssistant.PrescriptionUsageToolName} to count what the practice prescribed and to find an item's itemKey, then " +
        $"{PracticeDataAssistant.PrescribedPatientsToolName} to list the patients who were issued it. " +
        "Prescription figures count only issued prescriptions, not drafts, rejected or cancelled ones; they show what was prescribed, not what patients took. " +
        $"State the period and report figures exactly as returned; patientCount includes patients who are no longer in the practice and so cannot be listed. Do not compute rates or trends the tools did not return; when the outcome is {PracticeDataAssistant.TooBroadOutcome}, ask for a narrower period or item. " +
        $"Use {PracticeDataAssistant.NoteSearchToolName} to find what clinical notes say. It returns excerpts of the notes the user may open: quote or summarize them, " +
        "and never present a count of excerpts as a measure of how many patients had something.";
}

public interface IPracticeDataAgentTool : IAgentTool;

public abstract class PracticeDataTool : IPracticeDataAgentTool
{
    public const int MaxLimit = 50;
    public const int DefaultLimit = 20;
    public const string FromArgument = "from";
    public const string ToArgument = "to";
    public const string LimitArgument = "limit";
    public const string CategoryArgument = "category";
    public const string SearchArgument = "search";
    public const string ItemKeyArgument = "itemKey";
    public const string QueryArgument = "query";

    /// <summary>The schema of the practice-local period, both days inclusive.</summary>
    protected const string PeriodProperties =
        $"\"{FromArgument}\":{{\"type\":\"string\",\"format\":\"date\"}},\"{ToArgument}\":{{\"type\":\"string\",\"format\":\"date\"}}";

    public abstract AgentToolDefinition Definition { get; }
    public abstract Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default);

    protected static string Required(AgentExecutionContext context, string key) =>
        context.Metadata is not null && context.Metadata.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidOperationException($"The practice data scope is missing {key}.");

    protected static Guid PracticeId(AgentExecutionContext context) =>
        Guid.TryParse(Required(context, AssistantRunMetadata.PracticeId), out Guid practiceId) && practiceId != Guid.Empty
            ? practiceId
            : throw new InvalidOperationException("The practice data scope has an invalid practiceId.");

    protected static int Limit(JsonElement arguments, int max) =>
        arguments.TryGetProperty(LimitArgument, out JsonElement value) && value.TryGetInt32(out int limit)
            ? Math.Clamp(limit, 1, max)
            : Math.Min(DefaultLimit, max);

    protected static string? OptionalText(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : null;

    /// <summary>The practice-local Gregorian period [from, to], both days inclusive, as UTC [start, end).</summary>
    protected static PracticePeriod Period(JsonElement arguments, AgentExecutionContext context)
    {
        DateOnly from = Date(arguments, FromArgument);
        DateOnly to = Date(arguments, ToArgument);
        if (to < from)
            throw new AssistantToolInputException($"{ToArgument} must be on or after {FromArgument}.");
        if (to.DayNumber - from.DayNumber >= PracticePrescriptionQueryLimits.MaxPeriodDays)
            throw new AssistantToolInputException($"The period may cover at most {PracticePrescriptionQueryLimits.MaxPeriodDays} days.");

        TimeZoneInfo timeZone = context.Metadata is not null && context.Metadata.TryGetValue(AssistantRunMetadata.TimeZone, out string? zone) && !string.IsNullOrWhiteSpace(zone)
            ? TimeZoneInfo.FindSystemTimeZoneById(zone)
            : TimeZoneInfo.Utc;
        return new(from, to, StartUtc(from, timeZone), StartUtc(to.AddDays(1), timeZone));
    }

    protected static AgentToolResult Result<T>(AgentToolCall call, T value)
    {
        JsonTypeInfo<T> typeInfo = (JsonTypeInfo<T>?)PracticeDataJsonSerializerContext.Default.GetTypeInfo(typeof(T))
            ?? throw new InvalidOperationException($"No source-generated JSON metadata is registered for {typeof(T).Name}.");
        return new(call.Id, JsonSerializer.Serialize(value, typeInfo));
    }

    protected static string Outcome(PracticePrescriptionQueryOutcome outcome) => outcome switch
    {
        PracticePrescriptionQueryOutcome.Answered => PracticeDataAssistant.AnsweredOutcome,
        PracticePrescriptionQueryOutcome.TooBroad => PracticeDataAssistant.TooBroadOutcome,
        _ => PracticeDataAssistant.InvalidOutcome
    };

    protected static DateOnly LocalDate(DateTime utc, string? timeZoneId) =>
        DateOnly.FromDateTime(string.IsNullOrWhiteSpace(timeZoneId)
            ? utc
            : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)));

    protected static string? TimeZoneId(AgentExecutionContext context) =>
        context.Metadata is not null && context.Metadata.TryGetValue(AssistantRunMetadata.TimeZone, out string? zone) ? zone : null;

    private static DateOnly Date(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String &&
        DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
            ? date
            : throw new AssistantToolInputException($"{name} must be a Gregorian date written as yyyy-MM-dd.");

    private static DateTime StartUtc(DateOnly date, TimeZoneInfo timeZone)
    {
        DateTime local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        // A day that starts inside a skipped daylight-saving hour starts at the end of that hour.
        while (timeZone.IsInvalidTime(local))
            local = local.AddMinutes(30);
        return TimeZoneInfo.ConvertTimeToUtc(local, timeZone);
    }

    protected sealed record PracticePeriod(DateOnly From, DateOnly To, DateTime StartUtc, DateTime EndUtc);
}

public sealed class PracticePrescriptionUsageTool(ISender sender) : PracticeDataTool
{
    private static readonly string Categories = string.Join(",", Enum.GetNames<PrescriptionItemCategory>().Select(name => $"\"{name}\""));

    public override AgentToolDefinition Definition { get; } = new(
        PracticeDataAssistant.PrescriptionUsageToolName,
        "Count the items the practice prescribed over a practice-local period (both days inclusive): per item, the issued prescriptions and distinct patients, most-used first. Optional category and search (reference code, or part of the name) narrow it.",
        $"{{\"type\":\"object\",\"properties\":{{{PeriodProperties},\"{CategoryArgument}\":{{\"type\":\"string\",\"enum\":[{Categories}]}},\"{SearchArgument}\":{{\"type\":\"string\",\"maxLength\":{PracticePrescriptionQueryLimits.MaxItemSearchLength}}},\"{LimitArgument}\":{{\"type\":\"integer\",\"minimum\":1,\"maximum\":{MaxLimit}}}}},\"required\":[\"{FromArgument}\",\"{ToArgument}\"],\"additionalProperties\":false}}");

    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument document = JsonDocument.Parse(call.ArgumentsJson);
        JsonElement arguments = document.RootElement;
        PracticePeriod period = Period(arguments, context);
        PrescriptionItemCategory? category = OptionalText(arguments, CategoryArgument) is { } name
            ? Enum.TryParse(name, ignoreCase: true, out PrescriptionItemCategory parsed) && Enum.IsDefined(parsed)
                ? parsed
                : throw new AssistantToolInputException($"{CategoryArgument} is not a prescription item category.")
            : null;

        PracticePrescribedItemUsageDto usage = await sender.Send(new GetPracticePrescribedItemUsageQuery
        {
            ClinicId = PracticeId(context),
            FromUtc = period.StartUtc,
            ToUtc = period.EndUtc,
            Category = category,
            ItemSearch = OptionalText(arguments, SearchArgument),
            Take = Limit(arguments, MaxLimit)
        }, cancellationToken);

        string? timeZone = TimeZoneId(context);
        return Result(call, new PracticePrescriptionUsageResponse(
            Outcome(usage.Outcome),
            period.From,
            period.To,
            usage.PrescriptionCount,
            usage.PatientCount,
            [.. usage.Items.Select(item => new PracticePrescriptionUsageItem(
                item.ItemKey,
                item.ReferenceCode,
                item.DisplayName,
                item.Category.ToString(),
                item.PrescriptionCount,
                item.PatientCount,
                LocalDate(item.FirstIssuedAt, timeZone),
                LocalDate(item.LastIssuedAt, timeZone)))],
            usage.HasMore));
    }
}

public sealed class PracticePrescribedPatientsTool(ISender sender, IAssistantPatientSearch patients) : PracticeDataTool
{
    public override AgentToolDefinition Definition { get; } = new(
        PracticeDataAssistant.PrescribedPatientsToolName,
        $"List the patients who were issued one item over a practice-local period (both days inclusive), most recent first, with how often and when. {ItemKeyArgument} comes from {PracticeDataAssistant.PrescriptionUsageToolName}. Returns patient candidate tokens for the other patient tools.",
        $"{{\"type\":\"object\",\"properties\":{{\"{ItemKeyArgument}\":{{\"type\":\"string\",\"minLength\":1,\"maxLength\":{PracticePrescriptionQueryLimits.MaxItemKeyLength}}},{PeriodProperties},\"{LimitArgument}\":{{\"type\":\"integer\",\"minimum\":1,\"maximum\":{MaxLimit}}}}},\"required\":[\"{ItemKeyArgument}\",\"{FromArgument}\",\"{ToArgument}\"],\"additionalProperties\":false}}");

    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument document = JsonDocument.Parse(call.ArgumentsJson);
        JsonElement arguments = document.RootElement;
        PracticePeriod period = Period(arguments, context);
        string itemKey = OptionalText(arguments, ItemKeyArgument) ?? throw new AssistantToolInputException($"{ItemKeyArgument} is required.");

        PracticePrescribedItemPatientsDto result = await sender.Send(new GetPracticePrescribedItemPatientsQuery
        {
            ClinicId = PracticeId(context),
            FromUtc = period.StartUtc,
            ToUtc = period.EndUtc,
            ItemKey = itemKey,
            Take = Limit(arguments, MaxLimit)
        }, cancellationToken);

        IReadOnlyDictionary<Guid, AssistantSearchCandidate> described = await patients.DescribeAsync(
            Required(context, AssistantRunMetadata.PracticeId), Required(context, AssistantRunMetadata.AuthenticatedUserId), context.ExecutionId,
            [.. result.Patients.Select(patient => patient.PatientId)], cancellationToken);
        string? timeZone = TimeZoneId(context);
        PracticePrescribedPatient[] candidates = [.. result.Patients
            .Where(patient => described.ContainsKey(patient.PatientId))
            .Select(patient =>
            {
                AssistantSearchCandidate candidate = described[patient.PatientId];
                return new PracticePrescribedPatient(
                    candidate.CandidateToken,
                    candidate.DisplayName,
                    candidate.DateOfBirth,
                    candidate.MaskedPhone,
                    candidate.MaskedIdentification,
                    patient.PrescriptionCount,
                    LocalDate(patient.FirstIssuedAt, timeZone),
                    LocalDate(patient.LastIssuedAt, timeZone));
            })];

        return Result(call, new PracticePrescribedPatientsResponse(
            Outcome(result.Outcome),
            period.From,
            period.To,
            itemKey,
            result.PatientCount,
            candidates,
            // Patients on this page who are no longer current patients of the practice, so cannot be listed.
            result.Patients.Count - candidates.Length,
            result.PatientCount > result.Patients.Count));
    }
}

public sealed class PracticeNoteSearchTool(ISearchService search, IAssistantPatientSearch patients) : PracticeDataTool
{
    public const int MaxNotes = 20;
    public const int MaxQueryLength = 200;
    public const int ExcerptLength = 400;
    public const string NoteKind = "note";
    public const string StepKind = "step";

    /// <summary>Sea's step notes and step descriptions: the clinical text of the practice.</summary>
    private static readonly (string Index, string Kind)[] Sources =
    [
        (SeaSearchIndexes.Attachments, NoteKind),
        (SeaSearchIndexes.Events, StepKind)
    ];

    public override AgentToolDefinition Definition { get; } = new(
        PracticeDataAssistant.NoteSearchToolName,
        "Search the practice's clinical notes and step descriptions that the user may open, across all patients. Returns the best-matching excerpts with their patient.",
        $"{{\"type\":\"object\",\"properties\":{{\"{QueryArgument}\":{{\"type\":\"string\",\"minLength\":1,\"maxLength\":{MaxQueryLength}}},\"{LimitArgument}\":{{\"type\":\"integer\",\"minimum\":1,\"maximum\":{MaxNotes}}}}},\"required\":[\"{QueryArgument}\"],\"additionalProperties\":false}}");

    public override async Task<AgentToolResult> ExecuteAsync(AgentToolCall call, AgentExecutionContext context, CancellationToken cancellationToken = default)
    {
        using JsonDocument document = JsonDocument.Parse(call.ArgumentsJson);
        JsonElement arguments = document.RootElement;
        string query = OptionalText(arguments, QueryArgument) ?? throw new AssistantToolInputException($"{QueryArgument} is required.");
        if (query.Length > MaxQueryLength)
            throw new AssistantToolInputException($"{QueryArgument} may be at most {MaxQueryLength} characters.");
        int limit = Limit(arguments, MaxNotes);

        // Each source is searched on its own; Search pages over the hits Sea lets the user read. Relevance scores of
        // different indexes are not comparable, so the sources are interleaved by rank instead of merged by score.
        List<(SearchDocument Hit, string Kind)[]> ranked = [];
        bool hasMore = false;
        foreach ((string index, string kind) in Sources)
        {
            SearchResult result = await search.SearchAsync(index, query, new SearchOptions { Limit = limit }, cancellationToken);
            ranked.Add([.. result.Items.Select(hit => (hit, kind))]);
            hasMore |= result.HasMore;
        }

        (SearchDocument Hit, string Kind)[] interleaved = [.. Enumerable.Range(0, ranked.Max(source => source.Length))
            .SelectMany(rank => ranked.Where(source => rank < source.Length).Select(source => source[rank]))];
        (SearchDocument Hit, string Kind)[] selected = [.. interleaved.Take(limit)];
        hasMore |= interleaved.Length > limit;
        Guid[] patientIds = [.. selected.Select(hit => MetadataGuid(hit.Hit, SeaSearchIndexes.ProjectIdMetadata)).OfType<Guid>().Distinct()];
        IReadOnlyDictionary<Guid, AssistantSearchCandidate> described = await patients.DescribeAsync(
            Required(context, AssistantRunMetadata.PracticeId), Required(context, AssistantRunMetadata.AuthenticatedUserId), context.ExecutionId, patientIds, cancellationToken);

        return Result(call, new PracticeNoteSearchResponse(
            query,
            [.. selected.Select(hit =>
            {
                Guid? patientId = MetadataGuid(hit.Hit, SeaSearchIndexes.ProjectIdMetadata);
                AssistantSearchCandidate? patient = patientId is { } id && described.TryGetValue(id, out AssistantSearchCandidate? value) ? value : null;
                bool isStep = hit.Kind == StepKind;
                Guid? stepId = isStep
                    ? Guid.TryParse(hit.Hit.Id, out Guid eventId) ? (Guid?)eventId : null
                    : MetadataGuid(hit.Hit, SeaSearchIndexes.EventIdMetadata);
                return new PracticeNote(
                    hit.Kind,
                    stepId,
                    isStep ? hit.Hit.Title : null,
                    Excerpt(string.IsNullOrWhiteSpace(hit.Hit.Body) ? hit.Hit.Title : hit.Hit.Body, query),
                    patient?.CandidateToken,
                    patient?.DisplayName);
            })],
            hasMore));
    }

    /// <summary>A window of the text around the first query word it contains, or its start.</summary>
    internal static string Excerpt(string text, string query)
    {
        string normalized = text.ReplaceLineEndings(" ").Trim();
        if (normalized.Length <= ExcerptLength)
            return normalized;

        int match = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => normalized.IndexOf(word, StringComparison.CurrentCultureIgnoreCase))
            .Where(index => index >= 0)
            .DefaultIfEmpty(0)
            .Min();
        int start = Math.Clamp(match - ExcerptLength / 4, 0, normalized.Length - ExcerptLength);
        return (start > 0 ? "…" : "") + normalized.Substring(start, ExcerptLength) + (start + ExcerptLength < normalized.Length ? "…" : "");
    }

    private static Guid? MetadataGuid(SearchDocument hit, string key) =>
        hit.Metadata.TryGetValue(key, out object? value) && Guid.TryParse(value?.ToString(), out Guid id) && id != Guid.Empty ? id : null;
}
