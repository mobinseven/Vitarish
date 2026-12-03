using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Vitarish.Clinic.Application.Research;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.E2e.Infrastructure.Fixtures;

internal sealed class E2eResearchDecisionProvider(IRequestContext context, E2ePublicationDecisions publication) : IResearchDecisionProvider, IBoundedFileReadAuthority
{
    private const string Source = "e2e-research-fixture";
    private const string UnconfiguredReference = "fixture-no-matching-decision";
    private readonly Dictionary<ResearchDecisionScope, (ResearchDecision Decision, Guid? FileId)> enrolled = [];

    public void Enroll(
        ResearchDecisionScope scope, ResearchDecisionStatus status, string scenario, Guid? fileId = null)
    {
        if (!Owns(scope, RunResearchBackfill.BackgroundResource))
        {
            throw new UnauthorizedAccessException();
        }

        if (IsPublicationDecision(scope.Operation) && fileId is not null)
        {
            throw new ArgumentException(nameof(fileId));
        }

        var decision = new ResearchDecision(scope, status, Source, Guid.NewGuid().ToString("N"), null, scenario);
        if (IsPublicationDecision(scope.Operation))
        {
            publication.Enroll(decision);
            return;
        }

        enrolled[scope] = (decision, fileId);
    }

    public Task<ResearchDecision> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ResearchDecision? decision = null;
        if (IsPublicationDecision(scope.Operation) &&
            (Owns(scope, RunResearchBackfill.BackgroundResource) || Owns(scope, ResearchReleaseValidity.BackgroundResource)))
        {
            decision = publication.Find(scope);
        }
        else if (Owns(scope, RunResearchBackfill.BackgroundResource) && enrolled.TryGetValue(scope, out var grant))
        {
            decision = grant.Decision;
        }

        return Task.FromResult(decision ??
            new ResearchDecision(scope, ResearchDecisionStatus.Unavailable, Source, UnconfiguredReference, null, null));
    }

    public Task<bool> AllowsAsync(string tenantId, Guid fileId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(enrolled.Values.Any(grant => grant.FileId == fileId &&
            grant.Decision is { Scope.Operation: ResearchDecisionOperation.RetrieveSource, Status: ResearchDecisionStatus.Approved } decision &&
            decision.Scope.PracticeId == tenantId && Owns(decision.Scope, RunResearchBackfill.BackgroundResource)));
    }

    private bool Owns(ResearchDecisionScope scope, string resource) =>
        context.Authority == TenantBackgroundExecutor.BackgroundAuthority &&
        context.ResourceId == resource &&
        context.User is null && context.UserId is null &&
        string.Equals(context.TenantId, scope.PracticeId, StringComparison.Ordinal);

    private static bool IsPublicationDecision(ResearchDecisionOperation operation) =>
        operation is ResearchDecisionOperation.ApproveRuleset or ResearchDecisionOperation.ApproveDisclosurePolicy
            or ResearchDecisionOperation.ConfirmPublication or ResearchDecisionOperation.AdjudicateCase;
}

/// <summary>Retains fixture publication decisions for the lifetime of the isolated test host.</summary>
internal sealed class E2ePublicationDecisions
{
    private readonly ConcurrentDictionary<ResearchDecisionScope, ResearchDecision> decisions = new();

    public void Enroll(ResearchDecision decision) => decisions.AddOrUpdate(
        decision.Scope, decision with { CorrelationReference = InitialReference(decision) }, (_, previous) =>
            previous.Status == decision.Status && previous.SyntheticScenario == decision.SyntheticScenario
                ? previous
                : decision);

    public ResearchDecision? Find(ResearchDecisionScope scope) => decisions.GetValueOrDefault(scope);

    private static string InitialReference(ResearchDecision decision)
    {
        var scope = decision.Scope;
        string identity = FormattableString.Invariant(
            $"{scope.PracticeId}/{scope.Operation}/{scope.SubjectId}/{scope.Revision}/{decision.Status}/{decision.SyntheticScenario}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}
