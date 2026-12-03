using System.Text.Json;
using FluentAssertions;
using MediatR;
using Moq;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.PracticeData;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Medical.Application.Queries.Prescriptions;
using Vitarish.Medical.Domain.Enums.Prescriptions;
using Vitarish.Sea.Application.Search;
using Vitarish.Search.Application.Abstractions;
using Vitarish.Search.Domain.Models;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class PracticeDataToolsTests
{
    private const string PracticeId = "11111111-1111-1111-1111-111111111111";
    private const string UserId = "user-1";
    private const string TehranTimeZone = "Asia/Tehran";
    private readonly Mock<ISender> sender = new();
    private readonly Mock<IAssistantPatientSearch> patients = new();
    private readonly Mock<ISearchService> search = new();

    [Theory]
    [InlineData("practice", AssistantOperationsScope.TenantOwnerRole, true)]
    [InlineData("practice", AssistantOperationsScope.PlatformAdminRole, true)]
    [InlineData("practice", "Clinician", false)]
    [InlineData("practice", "Receptionist", false)]
    [InlineData("patient", AssistantOperationsScope.TenantOwnerRole, false)]
    public void Only_the_practice_owner_workspace_gets_practice_data(string subjectKind, string role, bool available)
    {
        PracticeDataAgentCapability capability = new([]);
        AssistantContext context = new(PracticeId, Guid.Empty, UserId, new HashSet<string>(), role, "en-US", "UTC", "conversation-1", SubjectKind: subjectKind);

        capability.IsAvailable(context).Should().Be(available);
    }

    [Fact]
    public async Task Usage_asks_for_the_practice_local_period_and_reports_local_dates()
    {
        GetPracticePrescribedItemUsageQuery? asked = null;
        sender.Setup(value => value.Send(It.IsAny<GetPracticePrescribedItemUsageQuery>(), It.IsAny<CancellationToken>()))
            .Callback<IRequest<PracticePrescribedItemUsageDto>, CancellationToken>((query, _) => asked = (GetPracticePrescribedItemUsageQuery)query)
            .ReturnsAsync(new PracticePrescribedItemUsageDto
            {
                Outcome = PracticePrescriptionQueryOutcome.Answered,
                PrescriptionCount = 4,
                PatientCount = 3,
                Items = [new("D1", "D1", "Nitrofurantoin", PrescriptionItemCategory.Drug, 4, 3,
                    new DateTime(2026, 1, 31, 21, 0, 0, DateTimeKind.Utc), new DateTime(2026, 2, 10, 8, 0, 0, DateTimeKind.Utc))],
                HasMore = true
            });

        JsonElement output = await RunAsync(new PracticePrescriptionUsageTool(sender.Object),
            """{"from":"2026-02-01","to":"2026-02-28","category":"drug","search":"nitro","limit":5}""");

        asked!.ClinicId.Should().Be(Guid.Parse(PracticeId));
        asked.FromUtc.Should().Be(new DateTime(2026, 1, 31, 20, 30, 0, DateTimeKind.Utc));
        asked.ToUtc.Should().Be(new DateTime(2026, 2, 28, 20, 30, 0, DateTimeKind.Utc));
        asked.Category.Should().Be(PrescriptionItemCategory.Drug);
        asked.ItemSearch.Should().Be("nitro");
        asked.Take.Should().Be(5);
        output.GetProperty("outcome").GetString().Should().Be("answered");
        output.GetProperty("patientCount").GetInt32().Should().Be(3);
        output.GetProperty("hasMore").GetBoolean().Should().BeTrue();
        JsonElement item = output.GetProperty("items")[0];
        item.GetProperty("category").GetString().Should().Be("Drug");
        item.GetProperty("firstIssuedOn").GetString().Should().Be("2026-02-01", "21:00 UTC is already the next day in the practice");
    }

    [Theory]
    [InlineData("""{"from":"2026-02-10","to":"2026-02-01"}""")]
    [InlineData("""{"from":"2026/02/01","to":"2026-02-10"}""")]
    [InlineData("""{"from":"2026-02-01","to":"2026-02-10","category":"surgery-room"}""")]
    [InlineData("""{"from":"2000-01-01","to":"2026-02-10"}""")]
    public async Task Invalid_usage_input_is_refused_before_reading(string arguments)
    {
        Func<Task> act = () => RunAsync(new PracticePrescriptionUsageTool(sender.Object), arguments);

        await act.Should().ThrowAsync<AssistantToolInputException>();
        sender.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Prescribed_patients_are_candidates_of_this_run_and_former_patients_are_left_out()
    {
        Guid current = Guid.NewGuid();
        Guid removed = Guid.NewGuid();
        DateTime issued = new(2026, 2, 3, 6, 0, 0, DateTimeKind.Utc);
        sender.Setup(value => value.Send(It.IsAny<GetPracticePrescribedItemPatientsQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PracticePrescribedItemPatientsDto
            {
                Outcome = PracticePrescriptionQueryOutcome.Answered,
                PatientCount = 3,
                Patients = [new(current, 2, issued, issued), new(removed, 1, issued, issued)]
            });
        patients.Setup(value => value.DescribeAsync(PracticeId, UserId, "run-1",
                It.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { current, removed })), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, AssistantSearchCandidate>
            {
                [current] = new("token-current", "Sara Example", new DateOnly(1990, 5, 1), "1****9", "0****1")
            });

        JsonElement output = await RunAsync(new PracticePrescribedPatientsTool(sender.Object, patients.Object),
            """{"itemKey":"D1","from":"2026-02-01","to":"2026-02-28"}""");

        output.GetProperty("patientCount").GetInt32().Should().Be(3);
        output.GetProperty("notListedCount").GetInt32().Should().Be(1, "a former patient is counted but cannot be listed");
        output.GetProperty("hasMore").GetBoolean().Should().BeTrue("Medical has a third patient beyond this page");
        JsonElement candidate = output.GetProperty("candidates").EnumerateArray().Single();
        candidate.GetProperty("candidateToken").GetString().Should().Be("token-current");
        candidate.GetProperty("displayName").GetString().Should().Be("Sara Example");
        candidate.GetProperty("prescriptionCount").GetInt32().Should().Be(2);
        output.GetRawText().Should().NotContain(current.ToString()).And.NotContain(removed.ToString(), "patient IDs never reach the model");
    }

    [Fact]
    public async Task Note_search_reads_only_Sea_clinical_text_and_names_the_patient()
    {
        Guid patientId = Guid.NewGuid();
        Guid stepId = Guid.NewGuid();
        Guid noteId = Guid.NewGuid();
        search.Setup(value => value.SearchAsync(SeaSearchIndexes.Attachments, "fever", It.Is<SearchOptions>(options => options.Limit == 2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result("fever", hasMore: false, Hit(noteId.ToString(), "text/plain", "Fever resolved by day 7.", 2.0, SeaSearchIndexes.Attachments,
                (SeaSearchIndexes.EventIdMetadata, stepId), (SeaSearchIndexes.ProjectIdMetadata, patientId))));
        search.Setup(value => value.SearchAsync(SeaSearchIndexes.Events, "fever", It.IsAny<SearchOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result("fever", hasMore: false,
                Hit(stepId.ToString(), "Follow-up visit", "Checked fever", 3.0, SeaSearchIndexes.Events, (SeaSearchIndexes.ProjectIdMetadata, patientId)),
                Hit(Guid.NewGuid().ToString(), "Intake", "No fever", 1.0, SeaSearchIndexes.Events)));
        patients.Setup(value => value.DescribeAsync(PracticeId, UserId, "run-1", It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, AssistantSearchCandidate>
            {
                [patientId] = new("token-patient", "Sara Example", null, "", "")
            });

        JsonElement output = await RunAsync(new PracticeNoteSearchTool(search.Object, patients.Object), """{"query":"fever","limit":2}""");

        JsonElement[] notes = [.. output.GetProperty("notes").EnumerateArray()];
        notes.Select(note => note.GetProperty("kind").GetString()).Should().Equal(
            [PracticeNoteSearchTool.NoteKind, PracticeNoteSearchTool.StepKind], "sources are interleaved by rank, not by scores of different indexes");
        notes[0].GetProperty("stepId").GetGuid().Should().Be(stepId);
        notes[0].GetProperty("excerpt").GetString().Should().Be("Fever resolved by day 7.");
        notes[0].GetProperty("patientCandidateToken").GetString().Should().Be("token-patient");
        notes[0].GetProperty("patientName").GetString().Should().Be("Sara Example");
        notes[1].GetProperty("stepTitle").GetString().Should().Be("Follow-up visit");
        notes[1].GetProperty("excerpt").GetString().Should().Be("Checked fever");
        output.GetProperty("hasMore").GetBoolean().Should().BeTrue("a third readable match did not fit");
        search.Verify(value => value.SearchAsync(It.Is<string?>(index => index != SeaSearchIndexes.Attachments && index != SeaSearchIndexes.Events),
            It.IsAny<string>(), It.IsAny<SearchOptions>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Note_search_reports_more_when_Search_has_more_readable_notes()
    {
        search.Setup(value => value.SearchAsync(SeaSearchIndexes.Attachments, "fever", It.IsAny<SearchOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result("fever", hasMore: true, Hit(Guid.NewGuid().ToString(), "text/plain", "Fever", 1.0, SeaSearchIndexes.Attachments)));
        search.Setup(value => value.SearchAsync(SeaSearchIndexes.Events, "fever", It.IsAny<SearchOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result("fever", hasMore: false));
        patients.Setup(value => value.DescribeAsync(PracticeId, UserId, "run-1", It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, AssistantSearchCandidate>());

        JsonElement output = await RunAsync(new PracticeNoteSearchTool(search.Object, patients.Object), """{"query":"fever","limit":5}""");

        output.GetProperty("notes").GetArrayLength().Should().Be(1);
        output.GetProperty("hasMore").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void An_excerpt_is_a_bounded_window_around_the_first_query_word()
    {
        string text = new string('a', 1_000) + " Fever came back " + new string('b', 1_000);

        string excerpt = PracticeNoteSearchTool.Excerpt(text, "fever");

        excerpt.Should().Contain("Fever came back").And.StartWith("…").And.EndWith("…");
        excerpt.Length.Should().Be(PracticeNoteSearchTool.ExcerptLength + 2);
        PracticeNoteSearchTool.Excerpt("short note", "absent").Should().Be("short note");
    }

    private static async Task<JsonElement> RunAsync(IAgentTool tool, string arguments)
    {
        AgentToolResult result = await tool.ExecuteAsync(
            new AgentToolCall("call-1", tool.Definition.Name, arguments),
            new AgentExecutionContext("run-1", new Dictionary<string, string>
            {
                [AssistantRunMetadata.PracticeId] = PracticeId,
                [AssistantRunMetadata.AuthenticatedUserId] = UserId,
                [AssistantRunMetadata.TimeZone] = TehranTimeZone
            }),
            CancellationToken.None);
        result.IsError.Should().BeFalse();
        return JsonDocument.Parse(result.Output).RootElement.Clone();
    }

    private static SearchResult Result(string query, bool hasMore, params SearchDocument[] hits) => new()
    {
        Items = hits,
        TotalCount = hits.Length,
        HasMore = hasMore,
        Query = query
    };

    private static SearchDocument Hit(string id, string title, string body, double score, string index, params (string Key, Guid Value)[] metadata) => new()
    {
        Id = id,
        Title = title,
        Body = body,
        TenantId = PracticeId,
        Type = "test",
        IndexName = index,
        Score = score,
        Metadata = metadata.ToDictionary(pair => pair.Key, pair => (object?)pair.Value.ToString())
    };
}
