using Microsoft.Extensions.DependencyInjection;
using Vitarish.Clinic.Application.Research;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

/// <summary>Resolves and audits reviewer approvals using the practice's internal decision scope.</summary>
internal sealed class ResearchReviewDecisionBridge(
    IRequestContext request,
    IResearchReviewAccess access,
    IServiceScopeFactory scopes) : IResearchDecisionProvider, IResearchDecisionAudit
{
    private const string UnavailableSource = "research-review";
    private const string UnavailableReference = "decision-provider-unavailable";

    public async Task<ResearchDecision> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken)
    {
        if (!await CanUseDecisionAsync(scope, cancellationToken))
        {
            return Unavailable(scope);
        }

        return await ResearchPracticeExecution.RunAsync(
            scopes, request, scope.PracticeId, ResearchReviewPermission.BackgroundResource,
            (services, token) => services.GetService<IResearchDecisionProvider>() is { } provider
                ? provider.ResolveAsync(scope, token)
                : Task.FromResult(Unavailable(scope)),
            cancellationToken);
    }

    public async Task RecordAsync(ResearchDecision decision, CancellationToken cancellationToken)
    {
        if (!await CanUseDecisionAsync(decision.Scope, cancellationToken))
        {
            throw new UnauthorizedAccessException();
        }

        await ResearchPracticeExecution.RunAsync(scopes, request, decision.Scope.PracticeId,
            ResearchReviewPermission.BackgroundResource, async (services, token) =>
            {
                await services.GetRequiredService<IResearchDecisionAudit>().RecordAsync(decision, token);
                return true;
            }, cancellationToken);
    }

    private async Task<bool> CanUseDecisionAsync(ResearchDecisionScope scope, CancellationToken cancellationToken) =>
        scope.Operation == ResearchDecisionOperation.AdjudicateCase &&
        (await access.GetReviewerAsync(cancellationToken))?.PracticeId == scope.PracticeId;

    private static ResearchDecision Unavailable(ResearchDecisionScope scope) =>
        new(scope, ResearchDecisionStatus.Unavailable, UnavailableSource, UnavailableReference, null, null);
}
