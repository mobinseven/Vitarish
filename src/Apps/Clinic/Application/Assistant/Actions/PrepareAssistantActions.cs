using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Intelligence.Application.PreparedActions;
using Vitarish.Intelligence.Domain.PreparedActions;

namespace Vitarish.Clinic.Application.Assistant.Actions;

public enum AssistantActionPreparationFailure
{
    CancellationTargetUnavailable,
    BookingTargetUnavailable,
    MoveTargetUnavailable
}

public sealed record AssistantActionPreparationResult(
    IReadOnlyList<AssistantAction> Actions,
    IReadOnlyCollection<AssistantActionPreparationFailure> Failures);

/// <summary>Verifies collected proposals and persists only those the current conversation can offer for confirmation.</summary>
public sealed class PrepareAssistantActions(
    PreparedActionLifecycle lifecycle,
    AssistantCapabilityRegistry capabilities,
    AppointmentActionReviewProjector appointmentReviews,
    TimeProvider timeProvider)
{
    public async Task<AssistantActionPreparationResult> PrepareAsync(
        AssistantResult result,
        AssistantContext context,
        Guid? selectedAppointmentId,
        CancellationToken cancellationToken)
    {
        DateTimeOffset preparedAt = timeProvider.GetUtcNow();
        List<AssistantAction> actions = [];
        HashSet<AssistantActionPreparationFailure> failures = [];
        foreach (AssistantPreparedAction prepared in result.PreparedActions)
        {
            AssistantActionPolicy? policy = capabilities.ResolveAction(prepared.ActionType);
            if (policy is null || !policy.RequiresConfirmation || prepared.ToolName is null ||
                capabilities.ResolveTool(prepared.ToolName) is not { } toolPolicy ||
                !string.Equals(toolPolicy.ActionType, policy.ActionType, StringComparison.Ordinal))
                throw new InvalidOperationException("The prepared action does not have a valid Clinic action policy.");

            PreparedAction action = ClinicPreparedActionMapping.ToPrepared(
                context, prepared, prepared.AgentRunId ?? result.AgentRunId, context.ConversationId,
                preparedAt, prepared.Expiration ?? preparedAt.Add(policy.DefaultProposalLifetime ?? TimeSpan.FromMinutes(30)),
                policy.Revision);
            AssistantAction clinicAction = ClinicPreparedActionMapping.ToClinic(action);
            if (RequiredBinding(clinicAction, context) is { } failure)
            {
                AssistantAction? bound = await appointmentReviews.BindTargetAsync(
                    context, clinicAction,
                    failure == AssistantActionPreparationFailure.BookingTargetUnavailable ? null : selectedAppointmentId,
                    cancellationToken);
                if (bound is null)
                {
                    failures.Add(failure);
                    continue;
                }
                action = action with { ReviewPayload = bound.ReviewPayload };
            }

            await lifecycle.PrepareAsync(action, cancellationToken);
            actions.Add(clinicAction);
        }

        return new(actions, failures.Order().ToArray());
    }

    public static AssistantMessage RecoveryMessage(AssistantActionPreparationFailure failure, AssistantContext context) =>
        new(AssistantMessageKind.MissingInformationRequest, failure switch
        {
            AssistantActionPreparationFailure.CancellationTargetUnavailable => AppointmentActionReviewProjector.RecoveryMessage(context),
            AssistantActionPreparationFailure.BookingTargetUnavailable => AppointmentActionReviewProjector.BookingRecoveryMessage(context),
            AssistantActionPreparationFailure.MoveTargetUnavailable => AppointmentActionReviewProjector.MoveRecoveryMessage(context),
            _ => throw new ArgumentOutOfRangeException(nameof(failure))
        });

    private static AssistantActionPreparationFailure? RequiredBinding(AssistantAction action, AssistantContext context)
    {
        if (AppointmentActionReviewProjector.IsCancellation(action))
            return AssistantActionPreparationFailure.CancellationTargetUnavailable;
        if (AppointmentActionReviewProjector.IsCandidateBooking(action))
            return AssistantActionPreparationFailure.BookingTargetUnavailable;
        if (context.IsVoice && AppointmentActionReviewProjector.IsMove(action))
            return AssistantActionPreparationFailure.MoveTargetUnavailable;
        return null;
    }
}
