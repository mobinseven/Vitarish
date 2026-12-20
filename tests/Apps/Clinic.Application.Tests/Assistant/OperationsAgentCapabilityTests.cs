using System.Text.Json;
using FluentAssertions;
using Moq;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Clinic.Application.Abstractions;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.Policies;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Operations;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Sea.Application.Abstractions;
using Vitarish.Sea.Application.Agents;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Assistant;

public sealed class OperationsAgentCapabilityTests
{
    [Fact]
    public async Task Prepared_booking_never_exposes_the_resolved_patient_id()
    {
        Guid patientId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Guid proposalId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        Guid shiftId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        Guid serviceId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        Guid providerId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        AgentSchedulingProposal proposal = new()
        {
            Id = proposalId,
            Operation = AgentSchedulingOperation.BookAppointment,
            Context = new("practice-1", "run-1", "call-1", "prepare_book_appointment", "owner-1"),
            Appointment = new(shiftId, new DateOnly(2030, 1, 2), patientId.ToString("D")),
            ExpiresAt = DateTimeOffset.Parse("2030-01-01T12:10:00Z")
        };
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.Setup(capability => capability.PrepareBookAppointmentAsync(
                It.IsAny<AgentSchedulingContext>(),
                It.Is<AgentAppointmentInput>(input => input.ReservingPartyId == patientId.ToString("D")),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<AgentSchedulingProposal>(
                AgentSchedulingStatus.Prepared,
                proposal,
                proposalId));
        Mock<IAssistantPatientSearch> search = new(MockBehavior.Strict);
        search.Setup(service => service.ResolveAsync("practice-1", "owner-1", "run-1", "opaque-candidate", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AssistantCandidateReference(patientId, "practice-1", "owner-1", "run-1", "Patient Example", "1******9", "0******1"));
        Mock<IAccessControlledShiftManager> shifts = new(MockBehavior.Strict);
        shifts.Setup(manager => manager.GetAsync(shiftId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ShiftReadDto>.Success(new ShiftReadDto
            {
                Id = shiftId,
                ServiceId = serviceId,
                ServiceProviderId = providerId,
                StartTime = new TimeOnly(9, 30),
                EndTime = new TimeOnly(10, 0),
                TimeZone = "Asia/Tehran"
            }));
        Mock<IServiceManager> services = new(MockBehavior.Strict);
        services.Setup(manager => manager.GetAsync(serviceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ServiceReadDto>.Success(new ServiceReadDto { Id = serviceId, Name = "Consultation" }));
        Mock<IServiceProviderManager> providers = new(MockBehavior.Strict);
        providers.Setup(manager => manager.GetAsync(providerId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ServiceProviderReadDto>.Success(new ServiceProviderReadDto { Id = providerId, Name = "Dr Example" }));
        Mock<IPatientDirectory> patients = new(MockBehavior.Strict);
        patients.Setup(directory => directory.FindByIdAsync(patientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PatientView { Id = patientId, Name = "Patient Example" });
        Mock<IShiftBookableDateQueryService> occurrences = new(MockBehavior.Strict);
        occurrences.Setup(item => item.GetScheduledDatesAsync(shiftId, It.IsAny<ShiftDateRangeQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, ShiftDateRangeQuery range, CancellationToken _) =>
                [new() { ShiftId = id, Date = range.DateFrom, StartTime = new(9, 30) }]);
        AppointmentPresentation presentation = new(shifts.Object, services.Object, providers.Object, patients.Object, occurrences.Object);
        PrepareScheduleActionTool tool = new(scheduling.Object, search.Object, ClinicAssistantActionToolNames.PrepareBookAppointment, presentation);
        AgentExecutionContext context = new("run-1", new Dictionary<string, string>
        {
            ["practiceId"] = "practice-1",
            ["authenticatedUserId"] = "owner-1"
        });

        AgentToolResult result = await tool.ExecuteAsync(
            new AgentToolCall("call-1", ClinicAssistantActionToolNames.PrepareBookAppointment, $$"""{"candidateToken":"opaque-candidate","shiftId":"{{shiftId:D}}","date":"2030-01-02"}"""),
            context);
        var action = tool.GetPreparedAction(result);

        result.Output.Should().NotContain(patientId.ToString("D")).And.NotContain("opaque-candidate");
        action.Should().NotBeNull();
        action!.ReviewDataJson.Should().NotContain(patientId.ToString("D")).And.NotContain("opaque-candidate");
        action.OwningId.Should().Be(proposalId);
        using JsonDocument review = JsonDocument.Parse(action.ReviewDataJson);
        JsonElement appointmentReview = review.RootElement.GetProperty("appointmentReview");
        appointmentReview.GetProperty("patientName").GetString().Should().Be("Patient Example");
        appointmentReview.GetProperty("serviceName").GetString().Should().Be("Consultation");
        appointmentReview.GetProperty("providerName").GetString().Should().Be("Dr Example");
        appointmentReview.GetProperty("date").GetString().Should().Be("2030-01-02");
        appointmentReview.GetProperty("shiftStartTime").GetString().Should().StartWith("09:30");
        appointmentReview.GetProperty("timeZone").GetString().Should().Be("Asia/Tehran");
        appointmentReview.GetProperty("status").GetString().Should().Be(nameof(ReservationStatus.Pending));
        scheduling.VerifyAll();
        search.VerifyAll();
        shifts.VerifyAll();
        services.VerifyAll();
        providers.VerifyAll();
        patients.VerifyAll();
    }

    [Fact]
    public void Sea_management_is_available_only_for_practice_operations_scope()
    {
        SeaManagementClinicToolAdapter tool = new(new Mock<ISeaManagementAgentTool>().Object);
        SeaManagementAgentCapability capability = new(tool);
        AssistantContext practice = new(
            "practice-1", Guid.Empty, "owner-1", new HashSet<string>(StringComparer.Ordinal),
            AssistantOperationsScope.TenantOwnerRole,
            "en-US", "UTC", "conversation-1", SubjectKind: "practice");
        AssistantContext patient = practice with { PatientId = Guid.NewGuid(), SubjectKind = "patient" };

        capability.IsAvailable(practice).Should().BeTrue();
        capability.IsAvailable(patient).Should().BeFalse();
    }

    [Fact]
    public async Task Appointment_administration_requires_trusted_confirmation_metadata()
    {
        Guid reservationId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        Mock<IAccessControlledReservationManager> reservations = new(MockBehavior.Strict);
        reservations.Setup(x => x.ConfirmReservationAsync(reservationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult.Success());
        AppointmentAdministrationAgentTool tool = new(
            reservations.Object,
            new Mock<IAccessControlledShiftManager>().Object,
            new Mock<IServiceManager>().Object,
            new Mock<IServiceTypeManager>().Object,
            new Mock<IServiceProviderManager>().Object,
            new Mock<IShiftBookingPolicyManager>().Object,
            new Mock<IShiftReminderPolicyManager>().Object,
            new Mock<IShiftBookableDateQueryService>().Object,
            new Mock<ITemporaryHoldManager>().Object);
        AgentToolCall call = new("call-1", "appointment_manage", $$"""{"operation":"confirm_reservation","payload":{"id":"{{reservationId:D}}"},"commit":true}""");

        AgentToolResult untrusted = await tool.ExecuteAsync(call, new AgentExecutionContext("run-1"));
        untrusted.Output.Should().Contain("prepared");
        reservations.Verify(x => x.ConfirmReservationAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);

        AgentToolResult trusted = await tool.ExecuteAsync(call, new AgentExecutionContext("run-1", new Dictionary<string, string>
        {
            ["confirmedAction"] = "true"
        }));
        trusted.Output.Should().Contain("true");
        reservations.Verify(x => x.ConfirmReservationAsync(reservationId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("\"Public\"", "\"Monday\"")]
    [InlineData("0", "1")]
    public async Task Appointment_administration_reads_enum_values_by_name_or_number(string visibility, string dayOfWeek)
    {
        Mock<IAccessControlledShiftManager> shifts = new(MockBehavior.Strict);
        Vitarish.Appointments.Domain.Dto.ShiftWriteDto? written = null;
        shifts.Setup(x => x.AddAsync(It.IsAny<Vitarish.Appointments.Domain.Dto.ShiftWriteDto>(), It.IsAny<CancellationToken>()))
            .Callback<Vitarish.Appointments.Domain.Dto.ShiftWriteDto, CancellationToken>((value, _) => written = value)
            .ReturnsAsync(EntityResult<Vitarish.Appointments.Domain.Dto.ShiftReadDto>.Success(new Vitarish.Appointments.Domain.Dto.ShiftReadDto()));
        AppointmentAdministrationAgentTool tool = new(
            new Mock<IAccessControlledReservationManager>().Object,
            shifts.Object,
            new Mock<IServiceManager>().Object,
            new Mock<IServiceTypeManager>().Object,
            new Mock<IServiceProviderManager>().Object,
            new Mock<IShiftBookingPolicyManager>().Object,
            new Mock<IShiftReminderPolicyManager>().Object,
            new Mock<IShiftBookableDateQueryService>().Object,
            new Mock<ITemporaryHoldManager>().Object);
        AgentToolCall call = new("call-1", "appointment_manage",
            $$"""{"operation":"create_shift","payload":{"visibility":{{visibility}},"dayOfWeek":{{dayOfWeek}},"startTime":"08:00","endTime":"12:00","timeZone":"UTC","totalSeats":4},"commit":true}""");

        AgentToolResult result = await tool.ExecuteAsync(call, new AgentExecutionContext("run-1", new Dictionary<string, string>
        {
            ["confirmedAction"] = "true"
        }));

        result.IsError.Should().BeFalse(result.Output);
        written.Should().NotBeNull();
        written!.Visibility.Should().Be(Vitarish.Appointments.Domain.Enums.ShiftVisibility.Public);
    }

    [Fact]
    public async Task Appointment_administration_commits_the_setup_records_a_new_clinic_needs()
    {
        Mock<IServiceManager> services = new(MockBehavior.Strict);
        services.Setup(x => x.AddAsync(It.IsAny<Vitarish.Appointments.Domain.Dto.ServiceWriteDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<Vitarish.Appointments.Domain.Dto.ServiceReadDto>.Success(new Vitarish.Appointments.Domain.Dto.ServiceReadDto()));
        Mock<IServiceProviderManager> providers = new(MockBehavior.Strict);
        providers.Setup(x => x.AddAsync(It.IsAny<Vitarish.Appointments.Domain.Dto.ServiceProviderWriteDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<Vitarish.Appointments.Domain.Dto.ServiceProviderReadDto>.Success(new Vitarish.Appointments.Domain.Dto.ServiceProviderReadDto()));
        Mock<IShiftBookingPolicyManager> bookingPolicies = new(MockBehavior.Strict);
        bookingPolicies.Setup(x => x.AddAsync(It.IsAny<Vitarish.Appointments.Domain.Dto.ShiftBookingPolicyWriteDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<Vitarish.Appointments.Domain.Dto.ShiftBookingPolicyReadDto>.Success(new Vitarish.Appointments.Domain.Dto.ShiftBookingPolicyReadDto()));
        AppointmentAdministrationAgentTool tool = new(
            new Mock<IAccessControlledReservationManager>().Object,
            new Mock<IAccessControlledShiftManager>().Object,
            services.Object,
            new Mock<IServiceTypeManager>().Object,
            providers.Object,
            bookingPolicies.Object,
            new Mock<IShiftReminderPolicyManager>().Object,
            new Mock<IShiftBookableDateQueryService>().Object,
            new Mock<ITemporaryHoldManager>().Object);
        AgentExecutionContext confirmed = new("run-1", new Dictionary<string, string> { ["confirmedAction"] = "true" });

        foreach (string operation in new[] { "create_service", "create_provider", "create_booking_policy" })
        {
            AgentToolResult result = await tool.ExecuteAsync(
                new AgentToolCall("call-1", "appointment_manage", $$"""{"operation":"{{operation}}","payload":{"name":"Setup"},"commit":true}"""),
                confirmed);
            result.IsError.Should().BeFalse(result.Output);
        }

        services.VerifyAll();
        providers.VerifyAll();
        bookingPolicies.VerifyAll();
    }

    [Fact]
    public async Task Appointment_administration_refuses_an_unreadable_payload_before_proposing_it()
    {
        Mock<IAccessControlledShiftManager> shifts = new(MockBehavior.Strict);
        AppointmentAdministrationAgentTool tool = new(
            new Mock<IAccessControlledReservationManager>().Object,
            shifts.Object,
            new Mock<IServiceManager>().Object,
            new Mock<IServiceTypeManager>().Object,
            new Mock<IServiceProviderManager>().Object,
            new Mock<IShiftBookingPolicyManager>().Object,
            new Mock<IShiftReminderPolicyManager>().Object,
            new Mock<IShiftBookableDateQueryService>().Object,
            new Mock<ITemporaryHoldManager>().Object);
        AgentToolCall call = new("call-1", "appointment_manage",
            """{"operation":"create_shift","payload":{"visibility":"Everyone","dayOfWeek":"Monday","startTime":"08:00","endTime":"12:00","timeZone":"UTC","totalSeats":4}}""");

        AgentToolResult result = await tool.ExecuteAsync(call, new AgentExecutionContext("run-1"));

        result.IsError.Should().BeTrue();
        result.Output.Should().Contain("invalid");
        tool.GetPreparedAction(result).Should().BeNull();
    }
    [Fact]
    public async Task Patient_search_returns_candidates_in_the_shape_the_result_parser_reads()
    {
        Mock<IAssistantPatientSearch> search = new(MockBehavior.Strict);
        search.Setup(service => service.SearchAsync("practice-1", "owner-1", "run-1", "Sara", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AssistantSearchResult([new AssistantSearchCandidate("opaque", "Sara", null, "1******9", "0******1")], false));
        SearchPatientsTool tool = new(search.Object, new Mock<IAppointmentSchedulingAgentCapability>(MockBehavior.Strict).Object);

        AgentToolResult result = await tool.ExecuteAsync(new AgentToolCall("call-1", "search_patients", """{"search":"Sara"}"""), PracticeExecution());

        AssistantSearchResult? parsed = System.Text.Json.JsonSerializer.Deserialize<AssistantSearchResult>(result.Output);
        parsed!.Candidates.Should().ContainSingle(candidate => candidate.CandidateToken == "opaque");
        parsed.HasMore.Should().BeFalse();
    }

    [Theory]
    [InlineData("2026-11-14T00:00:00")]
    [InlineData("14/11/2026")]
    public async Task An_unreadable_date_is_returned_to_the_model_as_a_correctable_tool_error(string dateFrom)
    {
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        ListOperationsAppointmentsTool handler = new(scheduling.Object, new(
            Mock.Of<IAccessControlledShiftManager>(), Mock.Of<IServiceManager>(),
            Mock.Of<IServiceProviderManager>(), Mock.Of<IPatientDirectory>(), Mock.Of<IShiftBookableDateQueryService>()));
        AssistantContext context = new(
            "practice-1", Guid.Empty, "owner-1", new HashSet<string>(StringComparer.Ordinal),
            AssistantOperationsScope.TenantOwnerRole, "en-US", "UTC", "conversation-1", SubjectKind: "practice");
        AgentExecutionContext execution = PracticeExecution();
        IAgentTool guarded = new AssistantToolDispatcher(new AssistantCapabilityRegistry(
                [], new AssistantAuthorizationPolicy(), new AssistantToolAvailabilityPolicy(), []))
            .CreateGuardedTools(context, execution, [handler], new Dictionary<string, string> { [handler.Definition.Name] = "Operations" })
            .Single();

        AgentToolResult result = await guarded.ExecuteAsync(
            new AgentToolCall("call-1", "list_operations_appointments", $$"""{"dateFrom":"{{dateFrom}}"}"""), execution);

        result.IsError.Should().BeTrue();
        result.Output.Should().Contain("dateFrom must be a Gregorian date written as yyyy-MM-dd");
        scheduling.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Appointment_identity_is_presented_for_each_reservation_and_stays_out_of_model_output()
    {
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        Mock<IAccessControlledShiftManager> shifts = new(MockBehavior.Strict);
        Mock<IServiceManager> services = new(MockBehavior.Strict);
        Mock<IServiceProviderManager> providers = new(MockBehavior.Strict);
        Mock<IPatientDirectory> patients = new(MockBehavior.Strict);
        DateOnly date = new(2030, 1, 2);
        ReservationReadDto first = Fixture("First patient", "Exam", "First provider");
        ReservationReadDto second = Fixture("Second patient", "Follow-up", "Second provider");
        ReservationReadDto incomplete = new() { Id = Guid.NewGuid(), ShiftId = Guid.NewGuid(), Date = date };
        shifts.Setup(query => query.GetAsync(incomplete.ShiftId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ShiftReadDto>.Failure());
        scheduling.Setup(capability => capability.ListAppointmentsAsync(It.IsAny<AgentSchedulingContext>(),
                It.IsAny<AgentAppointmentListRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<IReadOnlyList<ReservationReadDto>>(AgentSchedulingStatus.Succeeded, [first, second, incomplete]));

        Mock<IShiftBookableDateQueryService> occurrences = new(MockBehavior.Strict);
        occurrences.Setup(item => item.GetScheduledDatesAsync(It.IsAny<Guid>(), It.IsAny<ShiftDateRangeQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, ShiftDateRangeQuery range, CancellationToken _) =>
                [new() { ShiftId = id, Date = range.DateFrom, StartTime = new(9, 0) }]);
        ListOperationsAppointmentsTool tool = new(scheduling.Object,
            new(shifts.Object, services.Object, providers.Object, patients.Object, occurrences.Object));
        AgentToolResult result = await tool.ExecuteAsync(
            new("call-1", ClinicPresentableToolNames.ListOperationsAppointments, "{}"), PracticeExecution());

        result.Output.Should().NotContain("First patient").And.NotContain(first.ReservingPartyId);
        result.Output.Should().NotContain("Second provider").And.NotContain("Follow-up");
        result.Presentation!.Records.Select(record => record.Reference)
            .Should().Equal(first.Id.ToString(), second.Id.ToString(), incomplete.Id.ToString());
        result.Presentation.Records[0].Fields["patientName"].Value.GetString().Should().Be("First patient");
        result.Presentation.Records[0].Fields["serviceName"].Value.GetString().Should().Be("Exam");
        result.Presentation.Records[1].Fields["patientName"].Value.GetString().Should().Be("Second patient");
        result.Presentation.Records[1].Fields["serviceName"].Value.GetString().Should().Be("Follow-up");
        result.Presentation.Records[1].Fields["providerName"].Value.GetString().Should().Be("Second provider");
        result.Presentation.Records[2].Fields["providerName"].Value.GetString().Should().BeNull();

        ReservationReadDto Fixture(string patient, string service, string provider)
        {
            Guid patientId = Guid.NewGuid();
            Guid serviceId = Guid.NewGuid();
            Guid providerId = Guid.NewGuid();
            Guid shiftId = Guid.NewGuid();
            shifts.Setup(query => query.GetAsync(shiftId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(EntityResult<ShiftReadDto>.Success(new() { ServiceId = serviceId, ServiceProviderId = providerId }));
            services.Setup(query => query.GetAsync(serviceId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(EntityResult<ServiceReadDto>.Success(new() { Name = service }));
            providers.Setup(query => query.GetAsync(providerId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(EntityResult<ServiceProviderReadDto>.Success(new() { Name = provider }));
            patients.Setup(query => query.FindByIdAsync(patientId, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PatientView { Id = patientId, Name = patient });
            return new() { Id = Guid.NewGuid(), ShiftId = shiftId, Date = date, ReservingPartyId = patientId.ToString() };
        }
    }

    private static AgentExecutionContext PracticeExecution() => new("run-1", new Dictionary<string, string>
    {
        ["practiceId"] = "practice-1",
        ["patientId"] = Guid.Empty.ToString("D"),
        ["authenticatedUserId"] = "owner-1",
        ["subjectKind"] = "practice"
    });
}
