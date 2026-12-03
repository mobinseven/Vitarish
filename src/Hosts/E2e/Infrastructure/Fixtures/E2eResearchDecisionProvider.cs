using Vitarish.Clinic.Application.Research;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.E2e.Infrastructure.Fixtures;

internal sealed class E2eResearchDecisionProvider(IRequestContext context) : IResearchDecisionProvider, IBoundedFileReadAuthority
{
    private const string Source = "e2e-research-fixture";
    private const string UnconfiguredReference = "fixture-no-matching-decision";
    private readonly Dictionary<ResearchDecisionScope, (ResearchDecision Decision, Guid? FileId)> enrolled = [];

    public void Enroll(
        ResearchDecisionScope scope, ResearchDecisionStatus status, string scenario, Guid? fileId = null)
    {
        if (!Owns(scope))
        {
            throw new UnauthorizedAccessException();
        }

        enrolled[scope] = (new(scope, status, Source, Guid.NewGuid().ToString("N"), null, scenario), fileId);
    }

    public Task<ResearchDecision> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ResearchDecision decision = Owns(scope) && enrolled.TryGetValue(scope, out var grant)
            ? grant.Decision
            : new(scope, ResearchDecisionStatus.Unavailable, Source, UnconfiguredReference, null, null);
        return Task.FromResult(decision);
    }

    public Task<bool> AllowsAsync(string tenantId, Guid fileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(enrolled.Values.Any(grant => grant.FileId == fileId &&
            grant.Decision is { Scope.Operation: ResearchDecisionOperation.RetrieveSource, Status: ResearchDecisionStatus.Approved } decision &&
            decision.Scope.PracticeId == tenantId && Owns(decision.Scope)));
    }

    private bool Owns(ResearchDecisionScope scope) =>
        context.Authority == TenantBackgroundExecutor.BackgroundAuthority &&
        context.ResourceId == RunResearchBackfill.BackgroundResource &&
        context.User is null && context.UserId is null &&
        string.Equals(context.TenantId, scope.PracticeId, StringComparison.Ordinal);
}
