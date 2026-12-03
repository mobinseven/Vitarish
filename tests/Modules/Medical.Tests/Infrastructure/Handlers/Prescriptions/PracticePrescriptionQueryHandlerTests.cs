using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moq;
using Vitarish.Medical.Application.Queries.Prescriptions;
using Vitarish.Medical.Domain.Entities.Prescriptions;
using Vitarish.Medical.Domain.Enums.Prescriptions;
using Vitarish.Medical.Infrastructure.Data;
using Vitarish.Medical.Infrastructure.Handlers.Prescriptions;
using Vitarish.Requests.Application.Abstractions;

namespace Medical.Tests.Infrastructure.Handlers.Prescriptions;

public sealed class PracticePrescriptionQueryHandlerTests
{
    private static readonly DateTime From = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = new(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly Guid _clinicId = Guid.NewGuid();
    private readonly string _databaseName = $"practice-prescriptions-{Guid.NewGuid():N}";

    [Theory]
    [InlineData(PrescriptionStatus.Submitted, false)]
    [InlineData(PrescriptionStatus.AcceptedByProvider, true)]
    [InlineData(PrescriptionStatus.EditRequested, true)]
    [InlineData(PrescriptionStatus.Edited, true)]
    [InlineData(PrescriptionStatus.CancelRequested, true)]
    [InlineData(PrescriptionStatus.PaperFallback, true)]
    [InlineData(PrescriptionStatus.ManuallyReconciled, true)]
    [InlineData(PrescriptionStatus.Draft, false)]
    [InlineData(PrescriptionStatus.ReadyForSubmission, false)]
    [InlineData(PrescriptionStatus.Submitting, false)]
    [InlineData(PrescriptionStatus.RejectedByProvider, false)]
    [InlineData(PrescriptionStatus.NeedsCorrection, false)]
    [InlineData(PrescriptionStatus.Cancelled, false)]
    [InlineData(PrescriptionStatus.SyncPending, false)]
    [InlineData(PrescriptionStatus.SyncFailed, false)]
    [InlineData(PrescriptionStatus.DuplicateRisk, false)]
    [InlineData(PrescriptionStatus.ProviderUnavailable, false)]
    public async Task Only_issued_prescriptions_are_counted(PrescriptionStatus status, bool counted)
    {
        await AddAsync(_clinicId, Guid.NewGuid(), status, From.AddDays(3), Drug("D1", "Nitrofurantoin 100mg"));

        PracticePrescribedItemUsageDto usage = await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To });

        usage.Outcome.Should().Be(PracticePrescriptionQueryOutcome.Answered);
        usage.Items.Should().HaveCount(counted ? 1 : 0);
        usage.PrescriptionCount.Should().Be(counted ? 1 : 0);
    }

    [Fact]
    public async Task A_prescription_being_resubmitted_counts_only_after_an_accepted_submission()
    {
        Guid firstSubmission = await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.Submitting, From.AddDays(1), Drug("FIRST", "a"));
        Guid resubmitted = await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.Submitting, From.AddDays(2), Drug("EDITED", "b"));
        await AddSubmissionAsync(firstSubmission, PrescriptionStatus.Submitted);
        await AddSubmissionAsync(resubmitted, PrescriptionStatus.AcceptedByProvider);

        PracticePrescribedItemUsageDto usage = await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To });

        usage.Items.Select(item => item.ItemKey).Should().Equal("EDITED");
    }

    [Fact]
    public async Task Usage_counts_distinct_prescriptions_and_patients_per_item_most_used_first()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        await AddAsync(_clinicId, first, PrescriptionStatus.AcceptedByProvider, From.AddDays(1), Drug("D1", "Nitrofurantoin 100mg"), Drug("D2", "Ibuprofen 400mg"));
        await AddAsync(_clinicId, first, PrescriptionStatus.AcceptedByProvider, From.AddDays(9), Drug("D1", "Nitrofurantoin 100mg"));
        await AddAsync(_clinicId, second, PrescriptionStatus.PaperFallback, From.AddDays(20), Drug("D1", "Nitrofurantoin 100 mg tab"));

        PracticePrescribedItemUsageDto usage = await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To });

        usage.PrescriptionCount.Should().Be(3);
        usage.PatientCount.Should().Be(2);
        usage.Items.Select(item => item.ItemKey).Should().Equal("D1", "D2");
        PracticePrescribedItemUsage nitrofurantoin = usage.Items[0];
        nitrofurantoin.PrescriptionCount.Should().Be(3);
        nitrofurantoin.PatientCount.Should().Be(2);
        nitrofurantoin.DisplayName.Should().Be("Nitrofurantoin 100 mg tab", "the most recently issued name describes the item");
        nitrofurantoin.FirstIssuedAt.Should().Be(From.AddDays(1));
        nitrofurantoin.LastIssuedAt.Should().Be(From.AddDays(20));
    }

    [Fact]
    public async Task The_period_starts_inclusively_ends_exclusively_and_uses_the_submission_time()
    {
        await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, From, Drug("AT-START", "a"));
        await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, To, Drug("AT-END", "b"));
        await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, To.AddDays(-1), To.AddDays(2), [Drug("SUBMITTED-LATER", "c")]);

        PracticePrescribedItemUsageDto usage = await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To });

        usage.Items.Select(item => item.ItemKey).Should().Equal("AT-START");
    }

    [Fact]
    public async Task Another_clinics_prescriptions_are_not_counted()
    {
        Guid otherClinic = Guid.NewGuid();
        await AddAsync(otherClinic, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, From.AddDays(1), Drug("D1", "a"));

        PracticePrescribedItemUsageDto usage = await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To });

        usage.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Search_matches_the_code_exactly_or_the_name_in_part_and_category_narrows()
    {
        await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, From.AddDays(1),
            Drug("D1", "Nitrofurantoin 100mg"), Drug("D2", "Ibuprofen 400mg"), ("L1", "Urine culture", PrescriptionItemCategory.Lab));

        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemSearch = " NITRO " }))
            .Items.Select(item => item.ItemKey).Should().Equal("D1");
        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemSearch = "D2" }))
            .Items.Select(item => item.ItemKey).Should().Equal("D2");
        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemSearch = "d2" }))
            .Items.Select(item => item.ItemKey).Should().Equal(["D2"], "a reference code matches regardless of case");
        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, Category = PrescriptionItemCategory.Lab }))
            .Items.Select(item => item.ItemKey).Should().Equal("L1");
    }

    [Fact]
    public async Task An_uncoded_item_is_keyed_by_its_name_and_its_patients_can_be_listed()
    {
        Guid patientId = Guid.NewGuid();
        string longName = "Handwritten syrup " + new string('x', 300);
        await AddAsync(_clinicId, patientId, PrescriptionStatus.AcceptedByProvider, From.AddDays(1), Drug(null, "  " + longName + " "));

        PracticePrescribedItemUsageDto usage = await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To });
        PracticePrescribedItemPatientsDto patients = await PatientsAsync(new()
        {
            ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemKey = usage.Items.Single().ItemKey
        });

        usage.Items.Single().ItemKey.Should().Be(longName, "the key is the trimmed name, which the patients query accepts unchanged");
        usage.Items.Single().ReferenceCode.Should().BeNull();
        patients.Patients.Select(patient => patient.PatientId).Should().Equal(patientId);
    }

    [Fact]
    public async Task Patients_are_listed_most_recent_first_with_the_total_beyond_the_page()
    {
        Guid earlier = Guid.NewGuid();
        Guid later = Guid.NewGuid();
        Guid latest = Guid.NewGuid();
        await AddAsync(_clinicId, earlier, PrescriptionStatus.AcceptedByProvider, From.AddDays(1), Drug("D1", "a"));
        await AddAsync(_clinicId, later, PrescriptionStatus.AcceptedByProvider, From.AddDays(5), Drug("D1", "a"));
        await AddAsync(_clinicId, earlier, PrescriptionStatus.AcceptedByProvider, From.AddDays(6), Drug("D1", "a"));
        await AddAsync(_clinicId, latest, PrescriptionStatus.AcceptedByProvider, From.AddDays(7), Drug("D1", "a"));
        await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, From.AddDays(8), Drug("D2", "b"));

        PracticePrescribedItemPatientsDto patients = await PatientsAsync(new()
        {
            ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemKey = "D1", Take = 2
        });

        patients.PatientCount.Should().Be(3);
        patients.Patients.Select(patient => patient.PatientId).Should().Equal(latest, earlier);
        patients.Patients[1].PrescriptionCount.Should().Be(2);
        patients.Patients[1].FirstIssuedAt.Should().Be(From.AddDays(1));
    }

    [Fact]
    public async Task An_invalid_question_reads_nothing()
    {
        await AddAsync(_clinicId, Guid.NewGuid(), PrescriptionStatus.AcceptedByProvider, From.AddDays(1), Drug("D1", "a"));

        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = To, ToUtc = From })).Outcome
            .Should().Be(PracticePrescriptionQueryOutcome.Invalid);
        (await UsageAsync(new() { ClinicId = Guid.Empty, FromUtc = From, ToUtc = To })).Outcome
            .Should().Be(PracticePrescriptionQueryOutcome.Invalid);
        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = From.AddDays(PracticePrescriptionQueryLimits.MaxPeriodDays + 2) })).Outcome
            .Should().Be(PracticePrescriptionQueryOutcome.Invalid);
        (await UsageAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemSearch = new string('x', PracticePrescriptionQueryLimits.MaxItemSearchLength + 1) })).Outcome
            .Should().Be(PracticePrescriptionQueryOutcome.Invalid);
        (await PatientsAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemKey = new string('x', PracticePrescriptionQueryLimits.MaxItemKeyLength + 1) })).Outcome
            .Should().Be(PracticePrescriptionQueryOutcome.Invalid);
        (await PatientsAsync(new() { ClinicId = _clinicId, FromUtc = From, ToUtc = To, ItemKey = " " })).Outcome
            .Should().Be(PracticePrescriptionQueryOutcome.Invalid);
    }

    private async Task<PracticePrescribedItemUsageDto> UsageAsync(GetPracticePrescribedItemUsageQuery query)
    {
        await using PrescriptionDbContext database = CreateDatabase();
        return await new GetPracticePrescribedItemUsageHandler(database).Handle(query, CancellationToken.None);
    }

    private async Task<PracticePrescribedItemPatientsDto> PatientsAsync(GetPracticePrescribedItemPatientsQuery query)
    {
        await using PrescriptionDbContext database = CreateDatabase();
        return await new GetPracticePrescribedItemPatientsHandler(database).Handle(query, CancellationToken.None);
    }

    private PrescriptionDbContext CreateDatabase()
    {
        DbContextOptions<PrescriptionDbContext> options = new DbContextOptionsBuilder<PrescriptionDbContext>()
            .UseInMemoryDatabase(_databaseName)
            .Options;
        Mock<IRequestContext> context = new();
        _ = context.SetupGet(value => value.TenantId).Returns(_clinicId.ToString());
        return new PrescriptionDbContext(options, context.Object, Mock.Of<IHttpContextAccessor>(), []);
    }

    private static (string? Code, string Name, PrescriptionItemCategory Category) Drug(string? code, string name) =>
        (code, name, PrescriptionItemCategory.Drug);

    private Task<Guid> AddAsync(Guid clinicId, Guid patientId, PrescriptionStatus status, DateTime createdAt,
        params (string? Code, string Name, PrescriptionItemCategory Category)[] items) =>
        AddAsync(clinicId, patientId, status, createdAt, null, items);

    private async Task AddSubmissionAsync(Guid prescriptionId, PrescriptionStatus canonicalStatus)
    {
        await using PrescriptionDbContext database = CreateDatabase();
        _ = database.PrescriptionSubmissions.Add(new PrescriptionProviderSubmission
        {
            Id = Guid.NewGuid(),
            PrescriptionRecordId = prescriptionId,
            ProviderKey = "PROVIDER",
            OperationName = "submit",
            CanonicalStatus = canonicalStatus,
            SubmittedAt = From
        });
        _ = await database.SaveChangesAsync();
    }

    private async Task<Guid> AddAsync(
        Guid clinicId,
        Guid patientId,
        PrescriptionStatus status,
        DateTime createdAt,
        DateTime? submittedAt,
        (string? Code, string Name, PrescriptionItemCategory Category)[] items)
    {
        await using PrescriptionDbContext database = CreateDatabase();
        PrescriptionRecord record = new()
        {
            Id = Guid.NewGuid(),
            TenantId = _clinicId.ToString(),
            DoctorId = Guid.NewGuid(),
            ClinicId = clinicId,
            PatientId = patientId,
            Status = status,
            CreatedAt = createdAt,
            SubmittedAt = submittedAt,
            Items = [.. items.Select((item, index) => new PrescriptionItem
            {
                Id = Guid.NewGuid(),
                Category = item.Category,
                ReferenceCode = item.Code,
                DisplayName = item.Name,
                SortOrder = index
            })]
        };
        _ = database.Prescriptions.Add(record);
        _ = await database.SaveChangesAsync();
        return record.Id;
    }
}
