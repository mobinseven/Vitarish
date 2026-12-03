using System.Security.Claims;
using Vitarish.Clinic.Application;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.E2e.Infrastructure.Fixtures;

internal static class E2eResearchReports
{
    public static readonly Guid OwnerId = Guid.Parse("7f18b202-b197-418a-aa5e-28ae87015ede");
    public static readonly Guid PracticeId = Guid.Parse("19b42a39-ae26-4719-a91d-47bd7ac08bef");
    public static readonly Guid ResponseCitationId = Guid.Parse("197b56a1-620e-47de-befc-bedf8f0eba0f");
    public static readonly Guid AttendanceCitationId = Guid.Parse("197b56a1-620e-47de-befc-bedf8f0eba10");
    public const string OwnerName = "e2e-research-owner";
    public const string Hostname = "research-proof.localhost";

    private const int CohortSize = 100;
    private const int AmbiguousChartIndex = 0;
    private static readonly Guid ReviewCommandId = Guid.Parse("ac3d8d85-67b1-42b0-8d01-88a652e1c967");
    private const string Resolved = "resolved";
    private const string Persistent = "persistent";
    private const string Missing = "missing";
    private const string Attended = "attended";
    private const string Missed = "missed";
    private const string TreatmentEnglish = "2026-03-31: Uncomplicated cystitis. Nitrofurantoin administered.";
    private const string TreatmentPersian = "2026-03-31: سیستیت بدون عارضه. نیتروفورانتوئین مصرف شد.";
    private const string ResolutionEnglish = "2026-04-07: Symptoms resolved.";
    private const string ResolutionPersian = "2026-04-07: علائم رفع شد.";
    private const string PersistenceEnglish = "2026-04-07: Symptoms persisted.";
    private const string PersistencePersian = "2026-04-07: علائم ادامه داشت.";
    private const string Attendance = "2026-03-31: Follow-up appointment attended.";
    private const string NonAttendance = "2026-03-31: Follow-up appointment missed.";
    private static readonly DateOnly TreatmentDate = new(2026, 3, 31);
    private static readonly ResearchReportPeriod Period = new(new(2026, 1, 1), new(2026, 4, 1));
    private static readonly DateTimeOffset PeriodClosed = new(2026, 3, 31, 20, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff = PeriodClosed.AddDays(14);

    private static readonly FixtureDefinition Response = new(
        new(new(Guid.Parse("5d6a2892-ce5a-41d1-b152-c1bd69fc48ab"), 1), Cells(Resolved, Persistent, Missing),
            [
                new("documented-resolution", Cells(Resolved), Cells(Resolved, Persistent), 1),
                new("sensitivity-low", Cells(Resolved), Cells(Resolved, Persistent, Missing), 0),
                new("sensitivity-high", Cells(Resolved, Missing), Cells(Resolved, Persistent, Missing), 0)
            ], 10, TimeSpan.FromDays(7)), AssessResponse);

    private static readonly FixtureDefinition FollowUp = new(
        new(new(Guid.Parse("7d274c1f-4769-432b-b17e-44e867e48300"), 1), Cells(Attended, Missed),
            [new("attendance", Cells(Attended), Cells(Attended, Missed), 0)], 10, TimeSpan.Zero), AssessAttendance);

    private static readonly Guid WithheldRevision = Guid.Parse("197b56a1-620e-47de-befc-bedf8f0eba11");
    private static readonly FixtureDefinition WithheldAttendance = new(
        new(new(Guid.Parse("7d274c1f-4769-432b-b17e-44e867e48301"), 1), Cells(Attended, Missed),
            [new("attendance", Cells(Attended), Cells(Attended, Missed), 0)], 40, TimeSpan.Zero), AssessAttendance);

    public static IReadOnlyList<ResearchReportOption> Catalog { get; } =
    [
        new(Response.Definition.Identity, "Antibiotic response", Period),
        new(FollowUp.Definition.Identity, "Follow-up appointment attendance", Period),
        new(WithheldAttendance.Definition.Identity, "Attendance with a stricter disclosure threshold", Period)
    ];

    public static IEnumerable<PatientWriteDto> Charts()
    {
        for (int index = 0; index < CohortSize; index++)
        {
            bool persian = index % 2 == 0;
            string treatment = persian ? TreatmentPersian : TreatmentEnglish;
            string? outcome = index < 76
                ? (persian ? ResolutionPersian : ResolutionEnglish)
                : index < 90 ? (persian ? PersistencePersian : PersistenceEnglish) : null;
            string appointment = index < 66 ? Attendance : NonAttendance;
            string note = outcome is null
                ? string.Join('\n', treatment, appointment)
                : string.Join('\n', treatment, outcome, appointment);
            if (index == AmbiguousChartIndex)
            {
                note = string.Join('\n', note, persian ? PersistencePersian : PersistenceEnglish);
            }

            yield return new PatientWriteDto
            {
                Id = ChartId(index),
                Name = $"Synthetic research patient {index + 1}",
                Template = false,
                ClinicalNotes = note,
                DateOfBirth = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
        }
    }

    public static async Task PublishAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var fixture = scope.ServiceProvider;
        string practice = PracticeId.ToString();
        fixture.GetRequiredService<IBackgroundRequestContextWriter>().SetContext(new(
            TenantBackgroundExecutor.BackgroundAuthority, ClinicTenant.AppId, null, practice,
            RunResearchBackfill.BackgroundResource, Guid.NewGuid().ToString()));
        var inventory = fixture.GetRequiredService<IResearchInventory>();
        var watermark = await inventory.CaptureAsync(cancellationToken);
        var decisions = fixture.GetRequiredService<E2eResearchDecisionProvider>();
        var charts = await inventory.ReadSourcesAsync(ResearchSourceKind.Chart, null, 500, cancellationToken);
        if (charts.Count != CohortSize)
        {
            throw new InvalidOperationException("Synthetic research practice inventory has an unexpected chart count.");
        }

        foreach (var chart in charts)
        {
            var retrieval = new ResearchSourceRevision(watermark, chart).RetrievalScope();
            decisions.Enroll(retrieval, ResearchDecisionStatus.Approved, "seeded-chart-retrieval");
            decisions.Enroll(retrieval with { Operation = ResearchDecisionOperation.ProcessEvidence },
                ResearchDecisionStatus.Approved, "seeded-chart-processing");
        }

        foreach (var (definition, revision) in new[]
        {
            (Response, ResponseCitationId), (FollowUp, AttendanceCitationId), (WithheldAttendance, WithheldRevision)
        })
        {
            var identity = definition.Definition.Identity;
            var release = ResearchDecisionScope.ForPublication(practice, identity, revision);
            await decisions.EnrollApprovalAsync(ResearchDecisionScope.ForRuleset(practice, identity),
                ResearchDecisionStatus.Approved, "reviewed-fixture-rules", cancellationToken);
            await decisions.EnrollApprovalAsync(release with { Operation = ResearchDecisionOperation.ApproveDisclosurePolicy },
                ResearchDecisionStatus.Approved, "approved-fixture-disclosure", cancellationToken);
            await decisions.EnrollApprovalAsync(release, ResearchDecisionStatus.Approved, "approved-fixture-release", cancellationToken);
            var worker = fixture.GetRequiredService<RunResearchReport>();
            var outcome = await worker.ExecuteAsync(PracticeId, revision, definition, Period, PeriodClosed, Cutoff, cancellationToken);
            if (outcome == ResearchPublicationOutcome.Incomplete && revision == ResponseCitationId)
            {
                var stage = fixture.GetRequiredService<IResearchReviewStaging>();
                var item = await stage.StageAsync(watermark, definition.Definition, Period,
                    ChartId(AmbiguousChartIndex), cancellationToken);
                var reviewer = new ResearchReviewer(practice, OwnerId.ToString());
                var command = new ResearchReviewDecision(ReviewCommandId, item.CaseId, item.Version,
                    ResearchReviewChoice.Classify, ResearchReviewReason.OutcomeEstablished, Resolved);
                await decisions.EnrollApprovalAsync(AdjudicateResearchCase.DecisionScope(reviewer, item, command),
                    ResearchDecisionStatus.Approved, "seeded-case-adjudication", cancellationToken);
                await ReviewAsync(services, reviewer, command, cancellationToken);
                outcome = await worker.ExecuteAsync(PracticeId, revision, definition, Period, PeriodClosed, Cutoff, cancellationToken);
            }

            var expected = revision == WithheldRevision ? ResearchPublicationOutcome.Withheld : ResearchPublicationOutcome.Published;
            if (outcome != expected)
            {
                throw new InvalidOperationException($"Synthetic research publication failed with {outcome}.");
            }
        }
    }

    private static async Task ReviewAsync(
        IServiceProvider services, ResearchReviewer reviewer, ResearchReviewDecision command, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var fixture = scope.ServiceProvider;
        var accessor = fixture.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, reviewer.UserId)], "e2e-fixture"))
        };
        try
        {
            fixture.GetRequiredService<IRequestContextWriter>().SetContext(
                "e2e", ClinicTenant.AppId, reviewer.UserId, reviewer.PracticeId, reviewer.UserId);
            var outcome = await fixture.GetRequiredService<AdjudicateResearchCase>().ExecuteAsync(command, cancellationToken);
            if (outcome != ResearchReviewOutcome.Recorded)
            {
                throw new InvalidOperationException($"Synthetic research review failed with {outcome}.");
            }
        }
        finally
        {
            accessor.HttpContext = previous;
        }
    }

    private static Guid ChartId(int index) =>
        new(index + 1, 0x25a2, 0x4d34, [0x80, 0x98, 0x4f, 0xa8, 0xdb, 0x25, 0x63, 0xc3]);

    private static ResearchCaseAssessment AssessResponse(IReadOnlyList<ResearchPatientEvidence> evidence)
    {
        var lines = Lines(evidence);
        if (!lines.Contains(TreatmentEnglish) && !lines.Contains(TreatmentPersian))
        {
            return new(ResearchAssessmentStatus.Excluded);
        }

        if (!evidence.Any(item => item.Content.BirthDate is { } birth && birth <= TreatmentDate.AddYears(-18)))
        {
            return new(ResearchAssessmentStatus.NeedsReview);
        }

        bool resolved = lines.Contains(ResolutionEnglish) || lines.Contains(ResolutionPersian);
        bool persistent = lines.Contains(PersistenceEnglish) || lines.Contains(PersistencePersian);
        return resolved && persistent
            ? new(ResearchAssessmentStatus.NeedsReview)
            : new(ResearchAssessmentStatus.Classified, resolved ? Resolved : persistent ? Persistent : Missing);
    }

    private static ResearchCaseAssessment AssessAttendance(IReadOnlyList<ResearchPatientEvidence> evidence)
    {
        var lines = Lines(evidence);
        bool attended = lines.Contains(Attendance);
        bool missed = lines.Contains(NonAttendance);
        return (attended, missed) switch
        {
            (true, true) => new(ResearchAssessmentStatus.NeedsReview),
            (true, false) => new(ResearchAssessmentStatus.Classified, Attended),
            (false, true) => new(ResearchAssessmentStatus.Classified, Missed),
            _ => new(ResearchAssessmentStatus.Excluded)
        };
    }

    private static HashSet<string> Lines(IReadOnlyList<ResearchPatientEvidence> evidence) =>
        evidence.SelectMany(item => item.Content.Text.Split('\n', StringSplitOptions.TrimEntries))
            .ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> Cells(params string[] keys) => new(keys, StringComparer.Ordinal);

    private sealed record FixtureDefinition(
        ReviewedResearchDefinition Definition,
        Func<IReadOnlyList<ResearchPatientEvidence>, ResearchCaseAssessment> Evaluate) : IResearchCaseDefinition
    {
        public ResearchCaseAssessment Assess(
            ResearchReportPeriod period, IReadOnlyList<ResearchPatientEvidence> evidence, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return period == Period ? Evaluate(evidence) : new(ResearchAssessmentStatus.Excluded);
        }
    }
}
