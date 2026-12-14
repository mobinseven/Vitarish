using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Moq;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Clinic.Application.Abstractions;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Operations;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Application.GuidedSurfaces;
using Xunit;
using static Vitarish.Clinic.Application.Assistant.Operations.AppointmentAdministrationPayload;
using static Vitarish.Clinic.Application.Assistant.Operations.OperationsActionReview;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class AppointmentActionReviewProjectorTests
{
    private static readonly Guid ProposalId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000001");
    private static readonly Guid ReservationId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000002");
    private static readonly Guid ShiftId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000003");
    private static readonly Guid ServiceId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000004");
    private static readonly Guid ProviderId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000005");
    private static readonly Guid PatientId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000006");

    [Fact]
    public async Task Composite_cancellation_review_uses_the_current_persisted_target_and_adds_only_display_fields()
    {
        ReservationReadDto reservation = Reservation(ReservationId);
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.Setup(capability => capability.GetAppointmentAsync(
                It.Is<AgentSchedulingContext>(scope =>
                    scope.PracticeId == "practice-1" && scope.AgentRunId == "run-1" &&
                    scope.ToolCallId == "call-1" && scope.ToolName == AppointmentAdministrationToolName &&
                    scope.ActorId == "owner-1"),
                ReservationId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<ReservationReadDto>(AgentSchedulingStatus.Succeeded, reservation));

        AppointmentActionReviewProjector projector = Projector(scheduling.Object, reservation);
        AssistantAction action = CompositeCancellationAction(ReservationId);

        AssistantAction? bound = await projector.BindTargetAsync(PracticeContext(), action, ReservationId, default);
        bound.Should().NotBeNull();
        AssistantAction projected = await projector.ProjectAsync(PracticeContext(), bound!);
        (await projector.CanConfirmAsync(PracticeContext(), bound!, default)).Should().BeTrue();
        reservation.Date = reservation.Date.AddDays(1);
        (await projector.CanConfirmAsync(PracticeContext(), bound!, default)).Should().BeFalse();

        using JsonDocument review = JsonDocument.Parse(projected.ReviewPayload);
        JsonElement appointment = review.RootElement.GetProperty(ClinicAssistantActionReviewFields.AppointmentReview);
        appointment.GetProperty(ClinicAssistantAppointmentFields.PatientName).GetString().Should().Be("Sara Example");
        appointment.GetProperty(ClinicAssistantAppointmentFields.ServiceName).GetString().Should().Be("Consultation");
        appointment.GetProperty(ClinicAssistantAppointmentFields.ProviderName).GetString().Should().Be("Dr Example");
        appointment.GetProperty(ClinicAssistantAppointmentFields.Date).GetString().Should().Be("2026-11-30");
        appointment.GetProperty(ClinicAssistantAppointmentFields.ShiftStartTime).GetString().Should().Be("09:30");
        appointment.GetProperty(ClinicAssistantAppointmentFields.TimeZone).GetString().Should().Be("Asia/Tehran");
        appointment.GetProperty(ClinicAssistantAppointmentFields.Status).GetString().Should().Be(nameof(ReservationStatus.Confirmed));
        appointment.GetProperty(ClinicAssistantAppointmentFields.EstimatedSessionMinutes).GetDouble().Should().Be(30);
        appointment.TryGetProperty("id", out _).Should().BeFalse();
        review.RootElement.GetProperty("payload").GetProperty("id").GetString().Should().Be(ReservationId.ToString("D"));
        action.ReviewPayload.Should().NotContain(ClinicAssistantActionReviewFields.AppointmentReview);
        scheduling.VerifyAll();
    }

    [Fact]
    public async Task Legacy_cancellation_review_uses_its_matching_proposal_entity_and_returns_unavailable_when_missing()
    {
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        AppointmentActionReviewProjector projector = Projector(scheduling.Object, Reservation(ReservationId));
        AssistantAction action = LegacyCancellationAction(entityId: null);

        AssistantAction projected = await projector.ProjectAsync(PracticeContext(), action);

        using JsonDocument review = JsonDocument.Parse(projected.ReviewPayload);
        review.RootElement.GetProperty(ClinicAssistantActionReviewFields.AppointmentReview).ValueKind.Should().Be(JsonValueKind.Null);
        scheduling.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Legacy_cancellation_review_projects_the_matching_proposal_target()
    {
        ReservationReadDto reservation = Reservation(ReservationId);
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.Setup(capability => capability.GetAppointmentAsync(
                It.Is<AgentSchedulingContext>(scope =>
                    scope.PracticeId == "practice-1" && scope.AgentRunId == "run-1" &&
                    scope.ToolCallId == "call-1" && scope.ToolName == PrepareCancelAppointmentToolName &&
                    scope.ActorId == "owner-1"),
                ReservationId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<ReservationReadDto>(AgentSchedulingStatus.Succeeded, reservation));
        AppointmentActionReviewProjector projector = Projector(scheduling.Object, reservation);

        AssistantAction? bound = await projector.BindTargetAsync(PracticeContext(), LegacyCancellationAction(ReservationId), ReservationId, default);
        bound.Should().NotBeNull();
        AssistantAction projected = await projector.ProjectAsync(PracticeContext(), bound!);

        using JsonDocument review = JsonDocument.Parse(projected.ReviewPayload);
        string actionTypeProperty = JsonNamingPolicy.CamelCase.ConvertName(nameof(OperationsActionReview.ActionType));
        review.RootElement.GetProperty(actionTypeProperty).GetString().Should().Be(CancelAppointmentActionType);
        review.RootElement.TryGetProperty(nameof(OperationsActionReview.ActionType), out _).Should().BeFalse();
        JsonElement appointment = review.RootElement.GetProperty(ClinicAssistantActionReviewFields.AppointmentReview);
        appointment.ValueKind.Should().Be(JsonValueKind.Object, projected.ReviewPayload);
        appointment
            .GetProperty(ClinicAssistantAppointmentFields.PatientName).GetString().Should().Be("Sara Example");
        scheduling.VerifyAll();
    }

    [Fact]
    public async Task A_successful_lookup_for_a_different_reservation_is_not_projected()
    {
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.Setup(capability => capability.GetAppointmentAsync(
                It.IsAny<AgentSchedulingContext>(), ReservationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<ReservationReadDto>(AgentSchedulingStatus.Succeeded, Reservation(Guid.NewGuid())));
        AppointmentActionReviewProjector projector = Projector(scheduling.Object, Reservation(ReservationId));

        AssistantAction action = CompositeCancellationAction(ReservationId);
        (await projector.BindTargetAsync(PracticeContext(), action, ReservationId, default)).Should().BeNull();
        AssistantAction projected = await projector.ProjectAsync(PracticeContext(), action);

        using JsonDocument review = JsonDocument.Parse(projected.ReviewPayload);
        review.RootElement.GetProperty(ClinicAssistantActionReviewFields.AppointmentReview).ValueKind.Should().Be(JsonValueKind.Null);
        review.RootElement.GetProperty("payload").GetProperty("id").GetString().Should().Be(ReservationId.ToString("D"));
        scheduling.VerifyAll();
    }

    [Fact]
    public async Task Selection_mismatch_is_rejected_for_both_cancellation_tools_before_any_lookup()
    {
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        AppointmentActionReviewProjector projector = Projector(scheduling.Object, Reservation(ReservationId));
        Guid differentSelection = Guid.NewGuid();

        foreach (AssistantAction action in new[] { CompositeCancellationAction(ReservationId), LegacyCancellationAction(ReservationId) })
        {
            (await projector.BindTargetAsync(PracticeContext(), action, differentSelection, default)).Should().BeNull();
            (await projector.CanConfirmAsync(PracticeContext(), action, default)).Should().BeFalse();
        }

        scheduling.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(AgentSchedulingStatus.NotFound)]
    [InlineData(AgentSchedulingStatus.Forbidden)]
    public async Task Unavailable_target_cannot_be_bound_or_confirmed(AgentSchedulingStatus status)
    {
        ReservationReadDto reservation = Reservation(ReservationId);
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.SetupSequence(capability => capability.GetAppointmentAsync(
                It.IsAny<AgentSchedulingContext>(), ReservationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AgentSchedulingResult<ReservationReadDto>(AgentSchedulingStatus.Succeeded, reservation))
            .ReturnsAsync(new AgentSchedulingResult<ReservationReadDto>(status))
            .ReturnsAsync(new AgentSchedulingResult<ReservationReadDto>(status));
        AppointmentActionReviewProjector projector = Projector(scheduling.Object, reservation);
        AssistantAction action = CompositeCancellationAction(ReservationId);

        AssistantAction? bound = await projector.BindTargetAsync(PracticeContext(), action, ReservationId, default);
        bound.Should().NotBeNull();
        (await projector.CanConfirmAsync(PracticeContext(), bound!, default)).Should().BeFalse();
        (await projector.BindTargetAsync(PracticeContext(), action, ReservationId, default)).Should().BeNull();
    }

    [Fact]
    public void Callback_presentation_is_ignored_by_model_serialization()
    {
        PresentableResult presentation = new(
            ClinicPresentedRecordKinds.Appointment,
            false,
            [new(
                ClinicPresentedRecordKinds.Appointment,
                ReservationId.ToString("D"),
                PresentableField.Date("2026-11-30"),
                new Dictionary<string, PresentableField>
                {
                    [ClinicAssistantAppointmentFields.PatientName] = PresentableField.Text("Private Patient Name"),
                    [ClinicAssistantAppointmentFields.ServiceName] = PresentableField.Text("Private Service Name"),
                    [ClinicAssistantAppointmentFields.ProviderName] = PresentableField.Text("Private Provider Name")
                })]);
        AssistantToolResult result = new("call-1", "{\"status\":\"succeeded\"}") { Presentation = presentation };

        string serialized = JsonSerializer.Serialize(result);

        serialized.Should().NotContain("Presentation");
        serialized.Should().NotContain("Private Patient Name");
        serialized.Should().NotContain("Private Service Name");
        serialized.Should().NotContain("Private Provider Name");
    }

    [Fact]
    public void Composite_appointment_tool_schema_still_declares_the_authoritative_cancel_operation()
    {
        AppointmentAdministrationAgentTool tool = new(
            Mock.Of<IAccessControlledReservationManager>(),
            Mock.Of<IAccessControlledShiftManager>(),
            Mock.Of<IServiceManager>(),
            Mock.Of<IServiceTypeManager>(),
            Mock.Of<IServiceProviderManager>(),
            Mock.Of<IShiftBookingPolicyManager>(),
            Mock.Of<IShiftReminderPolicyManager>(),
            Mock.Of<IShiftBookableDateQueryService>(),
            Mock.Of<ITemporaryHoldManager>());

        using JsonDocument schema = JsonDocument.Parse(tool.Definition.ParametersJsonSchema);
        schema.RootElement.GetProperty("properties").GetProperty("operation").GetProperty("enum")
            .EnumerateArray().Select(value => value.GetString())
            .Should().Contain(CancelReservationOperation);
    }

    [Fact]
    public async Task Voice_booking_review_resolves_authorized_records_and_replaces_model_supplied_details()
    {
        AppointmentActionReviewProjector projector = Projector(Mock.Of<IAppointmentSchedulingAgentCapability>(), Reservation(ReservationId));
        AssistantContext context = PracticeContext() with { IsVoice = true };
        JsonObject payload = new()
        {
            [OperationProperty] = CreateReservationOperation,
            [PayloadProperty] = JsonSerializer.SerializeToNode(new ReservationWriteDto
            {
                ShiftId = ShiftId,
                Date = new DateOnly(2026, 11, 30),
                ReservingPartyId = PatientId.ToString("D")
            }, PayloadJsonOptions),
            [ClinicAssistantActionReviewFields.AppointmentReview] = new JsonObject
            {
                [ClinicAssistantAppointmentFields.PatientName] = "Untrusted suggestion"
            }
        };
        AssistantAction booking = Action(AppointmentAdministrationToolName, payload.ToJsonString());

        AssistantAction reviewed = await projector.ProjectAsync(context, booking);
        JsonNode? details = JsonNode.Parse(reviewed.ReviewPayload)?[ClinicAssistantActionReviewFields.AppointmentReview];
        AppointmentActionReviewProjector.HasVoiceReview(reviewed).Should().BeTrue();
        (details?[ClinicAssistantAppointmentFields.PatientName]?.GetValue<string>()).Should().Be("Sara Example");
        (details?[ClinicAssistantAppointmentFields.ServiceName]?.GetValue<string>()).Should().Be("Consultation");
        (details?[ClinicAssistantAppointmentFields.ProviderName]?.GetValue<string>()).Should().Be("Dr Example");
        (details?[ClinicAssistantAppointmentFields.Date]?.GetValue<string>()).Should().Be("2026-11-30");
        (details?[ClinicAssistantAppointmentFields.ShiftStartTime]?.GetValue<string>()).Should().Be("09:30");

        AssistantAction denied = await projector.ProjectAsync(context with { PracticeId = "other" }, booking);
        AppointmentActionReviewProjector.HasVoiceReview(denied).Should().BeFalse();
    }

    private static AppointmentActionReviewProjector Projector(
        IAppointmentSchedulingAgentCapability scheduling,
        ReservationReadDto reservation)
    {
        Mock<IAccessControlledShiftManager> shifts = new(MockBehavior.Strict);
        shifts.Setup(manager => manager.GetAsync(ShiftId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ShiftReadDto>.Success(new ShiftReadDto
            {
                Id = ShiftId,
                ServiceId = ServiceId,
                ServiceProviderId = ProviderId,
                StartTime = new TimeOnly(9, 30),
                EndTime = new TimeOnly(10, 0),
                TimeZone = "Asia/Tehran"
            }));
        Mock<IServiceManager> services = new(MockBehavior.Strict);
        services.Setup(manager => manager.GetAsync(ServiceId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ServiceReadDto>.Success(new ServiceReadDto { Id = ServiceId, Name = "Consultation" }));
        Mock<IServiceProviderManager> providers = new(MockBehavior.Strict);
        providers.Setup(manager => manager.GetAsync(ProviderId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(EntityResult<ServiceProviderReadDto>.Success(new ServiceProviderReadDto { Id = ProviderId, Name = "Dr Example" }));
        Mock<IPatientDirectory> patients = new(MockBehavior.Strict);
        patients.Setup(directory => directory.FindByIdAsync(PatientId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PatientView { Id = PatientId, Name = "Sara Example" });

        return new(scheduling, new AppointmentPresentation(shifts.Object, services.Object, providers.Object, patients.Object));
    }

    private static ReservationReadDto Reservation(Guid id) => new()
    {
        Id = id,
        ShiftId = ShiftId,
        Date = new DateOnly(2026, 11, 30),
        Status = ReservationStatus.Confirmed,
        ReservingPartyId = PatientId.ToString("D"),
        EstimatedSessionLength = TimeSpan.FromMinutes(30)
    };

    private static AssistantAction CompositeCancellationAction(Guid targetId) => Action(
        AppointmentAdministrationToolName,
        new JsonObject
        {
            [OperationProperty] = CancelReservationOperation,
            [PayloadProperty] = new JsonObject { [IdProperty] = targetId.ToString("D") }
        }.ToJsonString());

    private static AssistantAction LegacyCancellationAction(Guid? entityId) =>
        Action(CancelAppointmentActionType, JsonSerializer.Serialize(new OperationsActionReview(
            CancelAppointmentActionType, ProposalId, null, null, null, null, entityId,
            nameof(ReservationStatus.Confirmed), null, DateTimeOffset.Parse("2030-01-01T00:00:00+00:00"))));

    private static AssistantAction Action(string actionType, string reviewPayload) => new(
        ProposalId,
        "run-1",
        "conversation-1",
        Guid.Empty,
        "practice-1",
        "owner-1",
        "Operations",
        actionType,
        ProposalId,
        reviewPayload,
        AssistantActionStatus.Proposed,
        DateTimeOffset.Parse("2030-01-01T00:00:00+00:00"),
        DateTimeOffset.Parse("2030-01-01T00:30:00+00:00"))
    {
        SubjectKind = AssistantSubjects.PracticeKind,
        ToolCallId = "call-1",
        ToolName = string.Equals(actionType, AppointmentAdministrationToolName, StringComparison.Ordinal)
            ? AppointmentAdministrationToolName
            : PrepareCancelAppointmentToolName
    };

    private static AssistantContext PracticeContext() => new(
        "practice-1",
        Guid.Empty,
        "owner-1",
        new HashSet<string>(StringComparer.Ordinal),
        AssistantOperationsScope.TenantOwnerRole,
        "fa-IR",
        "Asia/Tehran",
        "conversation-1",
        SubjectKind: AssistantSubjects.PracticeKind);
}
