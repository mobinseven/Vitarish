using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Moq;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Clinic.Application.Abstractions;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Capabilities;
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
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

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

    [Fact]
    public void Candidate_booking_without_an_authoritative_review_is_not_voice_eligible()
    {
        AssistantAction booking = Action("book_appointment", JsonSerializer.Serialize(new OperationsActionReview(
            BookAppointmentActionType, ProposalId,
            new OperationsPatientReview("Sara Example", "***1234", "0912***1234"),
            new OperationsAppointmentReview(ShiftId, new DateOnly(2026, 11, 30), TimeSpan.FromMinutes(30)),
            null, null, null, null, null, DateTimeOffset.Parse("2030-01-01T00:30:00+00:00"))));

        AppointmentActionReviewProjector.HasVoiceReview(booking).Should().BeFalse();
    }

    [Fact]
    public void Candidate_booking_requires_complete_identity_and_occurrence_details_for_voice_review()
    {
        OperationsActionReview review = new(
            BookAppointmentActionType,
            ProposalId,
            new OperationsPatientReview("Sara Example", "***1234", "0912***1234"),
            new OperationsAppointmentReview(ShiftId, new DateOnly(2026, 11, 30), TimeSpan.FromMinutes(30)),
            null, null, null, null, null, DateTimeOffset.Parse("2030-01-01T00:30:00+00:00"),
            new AppointmentReviewDetails("Sara Example", "Consultation", "Dr Example", new DateOnly(2026, 11, 30),
                new TimeOnly(9, 30), "Asia/Tehran", nameof(ReservationStatus.Pending), 30));
        AssistantAction booking = Action(BookAppointmentActionType, JsonSerializer.Serialize(review));
        AssistantAction incomplete = Action(BookAppointmentActionType, JsonSerializer.Serialize(review with
        {
            AppointmentReview = review.AppointmentReview! with { ProviderName = null }
        }));

        AppointmentActionReviewProjector.HasVoiceReview(booking).Should().BeTrue();
        AppointmentActionReviewProjector.HasVoiceReview(incomplete).Should().BeFalse();
    }

    [Fact]
    public async Task Candidate_booking_rechecks_the_exact_proposal_patient_and_current_shift_details()
    {
        CandidateBookingProjectorFixture fixture = new();
        AssistantAction action = CandidateBookingAction(CompleteBookingDetails());

        AssistantAction bound = await fixture.Projector.BindTargetAsync(PracticeContext(), action, null, default)
            ?? throw new InvalidOperationException("The synthetic booking review should bind.");
        AssistantAction readBack = await fixture.Projector.ProjectAsync(PracticeContext(), bound);

        AppointmentActionReviewProjector.HasVoiceReview(readBack).Should().BeTrue();
        readBack.ReviewPayload.Should().NotContain(PatientId.ToString("D")).And.NotContain("opaque-candidate");
        fixture.ProviderName = "Dr Changed";
        fixture.ShiftStartTime = new TimeOnly(10, 0);

        (await fixture.Projector.CanConfirmAsync(PracticeContext(), readBack, default)).Should().BeFalse();
        AssistantAction refreshed = await fixture.Projector.ProjectAsync(PracticeContext(), readBack);
        AppointmentActionReviewProjector.HasVoiceReview(refreshed).Should().BeFalse();
        refreshed.ReviewPayload.Should().NotContain(PatientId.ToString("D")).And.NotContain("opaque-candidate");
        fixture.Scheduling.VerifyAll();
        fixture.PatientSearch.VerifyAll();
    }

    [Fact]
    public async Task Prepared_persian_booking_uses_the_persisted_review_shape_and_hides_its_identity_binding()
    {
        CandidateBookingProjectorFixture fixture = new()
        {
            PatientName = "سارا احمدی",
            ServiceName = "مشاوره",
            ProviderName = "دکتر نمونه"
        };
        AssistantContext context = PracticeContext();
        AssistantAction prepared = await fixture.PrepareWithToolAsync(new DateOnly(2026, 12, 23), null);

        using (JsonDocument preparedReview = JsonDocument.Parse(prepared.ReviewPayload))
        {
            JsonElement review = preparedReview.RootElement.GetProperty(ClinicAssistantActionReviewFields.AppointmentReview);
            review.GetProperty(ClinicAssistantAppointmentFields.PatientName).GetString().Should().Be("سارا احمدی");
            review.GetProperty(ClinicAssistantAppointmentFields.ServiceName).GetString().Should().Be("مشاوره");
            review.GetProperty(ClinicAssistantAppointmentFields.ProviderName).GetString().Should().Be("دکتر نمونه");
            review.GetProperty(ClinicAssistantAppointmentFields.Date).GetString().Should().Be("2026-12-23");
            review.GetProperty(ClinicAssistantAppointmentFields.ShiftStartTime).GetString().Should().Be("09:30:00");
            review.GetProperty(ClinicAssistantAppointmentFields.EstimatedSessionMinutes).ValueKind.Should().Be(JsonValueKind.Null);
        }
        prepared.ReviewPayload.Should().NotContain(PatientId.ToString("D"))
            .And.NotContain("opaque-candidate")
            .And.NotContain(ClinicAssistantActionReviewFields.BookingIdentityFingerprint);

        AssistantAction bound = await fixture.Projector.BindTargetAsync(context, prepared, null, default)
            ?? throw new InvalidOperationException("The synthetic booking review should bind.");
        (await fixture.Projector.CanConfirmAsync(context, bound, default)).Should().BeTrue();
        AssistantAction projected = await fixture.Projector.ProjectAsync(context, bound);

        AppointmentActionReviewProjector.HasVoiceReview(projected).Should().BeTrue();
        using (JsonDocument projectedReview = JsonDocument.Parse(projected.ReviewPayload))
        {
            JsonElement review = projectedReview.RootElement.GetProperty(ClinicAssistantActionReviewFields.AppointmentReview);
            review.GetProperty(ClinicAssistantAppointmentFields.PatientName).GetString().Should().Be("سارا احمدی");
            review.GetProperty(ClinicAssistantAppointmentFields.ShiftStartTime).GetString().Should().Be("09:30:00");
        }
        projected.ReviewPayload.Should().NotContain(PatientId.ToString("D"))
            .And.NotContain("opaque-candidate")
            .And.NotContain(ClinicAssistantActionReviewFields.BookingIdentityFingerprint);

        fixture.CurrentProviderId = Guid.Parse("018f47c2-a6b7-7000-8000-000000000007");
        (await fixture.Projector.CanConfirmAsync(context, bound, default)).Should().BeFalse();
        AssistantAction changedProvider = await fixture.Projector.ProjectAsync(context, bound);
        AppointmentActionReviewProjector.HasVoiceReview(changedProvider).Should().BeFalse();
        changedProvider.ReviewPayload.Should().NotContain(ClinicAssistantActionReviewFields.BookingIdentityFingerprint);

        fixture.Scheduling.VerifyAll();
        fixture.PatientSearch.VerifyAll();
    }

    [Fact]
    public async Task Prepared_booking_rejects_a_same_name_shift_identity_change()
    {
        CandidateBookingProjectorFixture fixture = new();
        AssistantContext context = PracticeContext();
        AssistantAction prepared = await fixture.PrepareWithToolAsync(new DateOnly(2026, 12, 23), null);
        AssistantAction bound = await fixture.Projector.BindTargetAsync(context, prepared, null, default)
            ?? throw new InvalidOperationException("The synthetic booking review should bind.");
        AssistantAction projected = await fixture.Projector.ProjectAsync(context, bound);
        AppointmentActionReviewProjector.HasVoiceReview(projected).Should().BeTrue();

        fixture.ChangePreparedShiftId(Guid.Parse("018f47c2-a6b7-7000-8000-000000000008"));

        (await fixture.Projector.CanConfirmAsync(context, bound, default)).Should().BeFalse();
        AppointmentActionReviewProjector.HasVoiceReview(await fixture.Projector.ProjectAsync(context, bound)).Should().BeFalse();
        fixture.Scheduling.VerifyAll();
        fixture.PatientSearch.VerifyAll();
    }

    [Fact]
    public async Task Candidate_booking_is_unavailable_after_the_patient_leaves_the_current_candidate_scope()
    {
        CandidateBookingProjectorFixture fixture = new();
        AssistantAction action = CandidateBookingAction(CompleteBookingDetails());
        AssistantAction bound = await fixture.Projector.BindTargetAsync(PracticeContext(), action, null, default)
            ?? throw new InvalidOperationException("The synthetic booking review should bind.");
        AssistantAction readBack = await fixture.Projector.ProjectAsync(PracticeContext(), bound);
        AppointmentActionReviewProjector.HasVoiceReview(readBack).Should().BeTrue();
        fixture.Candidates = new Dictionary<Guid, AssistantSearchCandidate>();

        (await fixture.Projector.CanConfirmAsync(PracticeContext(), readBack, default)).Should().BeFalse();
        AppointmentActionReviewProjector.HasVoiceReview(
            await fixture.Projector.ProjectAsync(PracticeContext(), readBack)).Should().BeFalse();
        fixture.Scheduling.VerifyAll();
        fixture.PatientSearch.VerifyAll();
    }

    [Fact]
    public void Appointment_review_completeness_is_shared_by_json_nodes_elements_and_typed_details()
    {
        AppointmentReviewDetails complete = CompleteBookingDetails();
        JsonNode node = JsonSerializer.SerializeToNode(complete, WebJson)!;
        using JsonDocument document = JsonDocument.Parse(node.ToJsonString());
        JsonNode incomplete = JsonSerializer.SerializeToNode(complete with { ProviderName = null }, WebJson)!;
        using JsonDocument incompleteDocument = JsonDocument.Parse(incomplete.ToJsonString());

        AppointmentPresentation.IsCompleteReview(complete).Should().BeTrue();
        AppointmentPresentation.IsCompleteReview(node).Should().BeTrue();
        AppointmentPresentation.IsCompleteReview(document.RootElement).Should().BeTrue();
        AppointmentPresentation.IsCompleteReview(incomplete).Should().BeFalse();
        AppointmentPresentation.IsCompleteReview(incompleteDocument.RootElement).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Voice_move_binds_the_same_old_and_new_times_for_both_operations(bool dedicated)
    {
        AssistantContext context = PracticeContext() with { IsVoice = true };
        ReservationReadDto original = Reservation(ReservationId);
        ReservationReadDto current = original;
        DateOnly targetDate = original.Date.AddDays(7);
        AssistantAction action = dedicated
            ? Action(RescheduleAppointmentActionType, "{}") with { ToolName = ClinicAssistantActionToolNames.PrepareRescheduleAppointment }
            : Action(AppointmentAdministrationToolName, new JsonObject
            {
                [OperationProperty] = MoveReservationOperation,
                [PayloadProperty] = new JsonObject
                {
                    [IdProperty] = ReservationId.ToString("D"),
                    [TargetShiftIdProperty] = ShiftId.ToString("D"),
                    [TargetDateProperty] = targetDate.ToString("O")
                }
            }.ToJsonString());

        AgentSchedulingContext scope = new(context.PracticeId, action.AgentRunId, action.ToolCallId!, action.ToolName!,
            context.AuthenticatedUserId);
        Mock<IAppointmentSchedulingAgentCapability> scheduling = new(MockBehavior.Strict);
        scheduling.Setup(item => item.GetAppointmentAsync(scope, ReservationId, default))
            .ReturnsAsync(() => new AgentSchedulingResult<ReservationReadDto>(AgentSchedulingStatus.Succeeded, current));
        if (dedicated)
            scheduling.Setup(item => item.GetPreparedProposalAsync(scope, AgentSchedulingOperation.RescheduleAppointment, ProposalId, default))
                .ReturnsAsync(new AgentSchedulingResult<AgentSchedulingProposal>(AgentSchedulingStatus.Prepared, new()
                {
                    Id = ProposalId,
                    Context = scope,
                    Operation = AgentSchedulingOperation.RescheduleAppointment,
                    Reschedule = new(ReservationId, ShiftId, targetDate),
                    ExpectedAppointmentStatus = original.Status
                }));
        AppointmentActionReviewProjector projector = Projector(scheduling.Object, original);

        (await projector.BindTargetAsync(context, action, Guid.NewGuid(), default)).Should().BeNull();
        AssistantAction? bound = await projector.BindTargetAsync(context, action, ReservationId, default);
        bound.Should().NotBeNull();
        AssistantAction review = await projector.ProjectAsync(context, bound!);

        AppointmentActionReviewProjector.HasVoiceReview(review).Should().BeTrue();
        JsonObject spoken = JsonNode.Parse(review.ReviewPayload)!.AsObject();
        spoken[ClinicAssistantActionReviewFields.PreviousAppointmentReview]![ClinicAssistantAppointmentFields.Date]!
            .GetValue<string>().Should().Be(original.Date.ToString("O"));
        spoken[ClinicAssistantActionReviewFields.AppointmentReview]![ClinicAssistantAppointmentFields.Date]!
            .GetValue<string>().Should().Be(targetDate.ToString("O"));
        review.ReviewPayload.Should().NotContain(ClinicAssistantActionReviewFields.MoveTargetFingerprint)
            .And.NotContain(ReservationId.ToString("D"));
        (await projector.CanConfirmAsync(context, bound!, default)).Should().BeTrue();

        current = original with { Date = original.Date.AddDays(1) };
        (await projector.CanConfirmAsync(context, bound!, default)).Should().BeFalse();
        AppointmentActionReviewProjector.HasVoiceReview(await projector.ProjectAsync(context, bound!)).Should().BeFalse();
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

        Mock<IAssistantPatientSearch> patientSearch = new(MockBehavior.Strict);
        return new(scheduling, patientSearch.Object,
            new AppointmentPresentation(shifts.Object, services.Object, providers.Object, patients.Object,
                Occurrences(() => new TimeOnly(9, 30))));
    }

    private static IShiftBookableDateQueryService Occurrences(Func<TimeOnly> startTime)
    {
        Mock<IShiftBookableDateQueryService> occurrences = new(MockBehavior.Strict);
        occurrences.Setup(item => item.GetScheduledDatesAsync(It.IsAny<Guid>(), It.IsAny<ShiftDateRangeQuery>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid id, ShiftDateRangeQuery range, CancellationToken _) =>
                [new() { ShiftId = id, Date = range.DateFrom, StartTime = startTime() }]);
        return occurrences.Object;
    }

    private static AssistantAction CandidateBookingAction(AppointmentReviewDetails appointmentReview) =>
        Action(BookAppointmentActionType, JsonSerializer.Serialize(new OperationsActionReview(
            BookAppointmentActionType,
            ProposalId,
            new OperationsPatientReview("Sara Example", "***1234", "0912***1234"),
            new OperationsAppointmentReview(ShiftId, new DateOnly(2026, 11, 30), TimeSpan.FromMinutes(30)),
            null, null, null, null, null,
            DateTimeOffset.Parse("2030-01-01T00:30:00+00:00"),
            appointmentReview), WebJson));

    private static AppointmentReviewDetails CompleteBookingDetails() => new(
        "Sara Example", "Consultation", "Dr Example", new DateOnly(2026, 11, 30),
        new TimeOnly(9, 30), "Asia/Tehran", nameof(ReservationStatus.Pending), 30);

    private sealed class CandidateBookingProjectorFixture
    {
        public readonly Mock<IAppointmentSchedulingAgentCapability> Scheduling = new(MockBehavior.Strict);
        public readonly Mock<IAssistantPatientSearch> PatientSearch = new(MockBehavior.Strict);
        public readonly AgentSchedulingContext Scope = new(
            "practice-1", "run-1", "call-1", ClinicAssistantActionToolNames.PrepareBookAppointment, "owner-1");
        public Guid CurrentShiftId { get; set; } = ShiftId;
        public Guid CurrentServiceId { get; set; } = ServiceId;
        public Guid CurrentProviderId { get; set; } = ProviderId;
        public string PatientName { get; set; } = "Sara Example";
        public string ServiceName { get; set; } = "Consultation";
        public string ProviderName { get; set; } = "Dr Example";
        public TimeOnly ShiftStartTime { get; set; } = new(9, 30);
        public IReadOnlyDictionary<Guid, AssistantSearchCandidate> Candidates { get; set; } =
            new Dictionary<Guid, AssistantSearchCandidate>
            {
                [PatientId] = new("opaque-candidate", "Sara Example", null, "***1234", "0912***1234")
            };
        public AgentSchedulingProposal PreparedProposal { get; private set; } = null!;
        public AppointmentPresentation Presentation { get; }
        public AppointmentActionReviewProjector Projector { get; }

        public CandidateBookingProjectorFixture()
        {
            PreparedProposal = new()
            {
                Id = ProposalId,
                Operation = AgentSchedulingOperation.BookAppointment,
                Context = Scope,
                Appointment = new(ShiftId, new DateOnly(2026, 11, 30), PatientId.ToString("D"), TimeSpan.FromMinutes(30)),
                ExpiresAt = DateTimeOffset.Parse("2030-01-01T00:30:00+00:00")
            };
            Scheduling.Setup(capability => capability.GetPreparedProposalAsync(
                    Scope,
                    AgentSchedulingOperation.BookAppointment,
                    ProposalId,
                    It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult(new AgentSchedulingResult<AgentSchedulingProposal>(
                    AgentSchedulingStatus.Prepared, PreparedProposal, ProposalId)));
            PatientSearch.Setup(search => search.DescribeAsync(
                    "practice-1", "owner-1", "run-1",
                    It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(PatientId)),
                    It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => Candidates);

            Mock<IAccessControlledShiftManager> shifts = new(MockBehavior.Strict);
            shifts.Setup(manager => manager.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns((Guid shiftId, CancellationToken _) => Task.FromResult(EntityResult<ShiftReadDto>.Success(new ShiftReadDto
                {
                    Id = shiftId,
                    ServiceId = CurrentServiceId,
                    ServiceProviderId = CurrentProviderId,
                    StartTime = ShiftStartTime,
                    EndTime = new TimeOnly(10, 30),
                    TimeZone = "Asia/Tehran"
                })));
            Mock<IServiceManager> services = new(MockBehavior.Strict);
            services.Setup(manager => manager.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns((Guid serviceId, CancellationToken _) => Task.FromResult(
                    EntityResult<ServiceReadDto>.Success(new ServiceReadDto { Id = serviceId, Name = ServiceName })));
            Mock<IServiceProviderManager> providers = new(MockBehavior.Strict);
            providers.Setup(manager => manager.GetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                .Returns((Guid providerId, CancellationToken _) => Task.FromResult(EntityResult<ServiceProviderReadDto>.Success(new ServiceProviderReadDto
                {
                    Id = providerId,
                    Name = ProviderName
                })));
            Mock<IPatientDirectory> patients = new(MockBehavior.Strict);
            patients.Setup(directory => directory.FindByIdAsync(PatientId, It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult<PatientView?>(new PatientView { Id = PatientId, Name = PatientName }));

            Presentation = new AppointmentPresentation(shifts.Object, services.Object, providers.Object, patients.Object,
                Occurrences(() => ShiftStartTime));
            Projector = new(Scheduling.Object, PatientSearch.Object, Presentation);
        }

        public async Task<AssistantAction> PrepareWithToolAsync(DateOnly date, TimeSpan? duration)
        {
            PreparedProposal = PreparedProposal with
            {
                Appointment = new(CurrentShiftId, date, PatientId.ToString("D"), duration)
            };
            Candidates = new Dictionary<Guid, AssistantSearchCandidate>
            {
                [PatientId] = new("opaque-candidate", PatientName, null, "***1234", "0912***1234")
            };
            Scheduling.Setup(capability => capability.PrepareBookAppointmentAsync(
                    Scope,
                    It.Is<AgentAppointmentInput>(appointment =>
                        appointment.ShiftId == CurrentShiftId && appointment.Date == date &&
                        appointment.ReservingPartyId == PatientId.ToString("D") && appointment.EstimatedSessionLength == duration),
                    It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult(new AgentSchedulingResult<AgentSchedulingProposal>(
                    AgentSchedulingStatus.Prepared, PreparedProposal, ProposalId)));
            PatientSearch.Setup(search => search.ResolveAsync(
                    "practice-1", "owner-1", "run-1", "opaque-candidate", It.IsAny<CancellationToken>()))
                .Returns(() => Task.FromResult<AssistantCandidateReference?>(new AssistantCandidateReference(
                    PatientId, "practice-1", "owner-1", "run-1", PatientName, "***1234", "0912***1234")));

            PrepareScheduleActionTool tool = new(
                Scheduling.Object, PatientSearch.Object, ClinicAssistantActionToolNames.PrepareBookAppointment, Presentation);
            AgentExecutionContext context = new("run-1", new Dictionary<string, string>
            {
                [AssistantRunMetadata.PracticeId] = "practice-1",
                [AssistantRunMetadata.AuthenticatedUserId] = "owner-1"
            });
            AgentToolResult result = await tool.ExecuteAsync(
                new AgentToolCall("call-1", tool.Definition.Name,
                    $$"""{"candidateToken":"opaque-candidate","shiftId":"{{CurrentShiftId:D}}","date":"{{date:yyyy-MM-dd}}"}"""),
                context);
            AssistantPreparedAction prepared = tool.GetPreparedAction(result)
                ?? throw new InvalidOperationException("The synthetic schedule action should prepare.");
            return Action(prepared.ActionType, prepared.ReviewDataJson) with
            {
                ToolCallId = result.CallId,
                ToolName = tool.Definition.Name
            };
        }

        public void ChangePreparedShiftId(Guid shiftId)
        {
            CurrentShiftId = shiftId;
            PreparedProposal = PreparedProposal with
            {
                Appointment = PreparedProposal.Appointment! with { ShiftId = shiftId }
            };
        }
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
            : string.Equals(actionType, BookAppointmentActionType, StringComparison.Ordinal)
                ? ClinicAssistantActionToolNames.PrepareBookAppointment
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
