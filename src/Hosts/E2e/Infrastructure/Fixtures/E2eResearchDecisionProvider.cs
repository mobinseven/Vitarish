using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Vitarish.Parties.Application.Abstractions;
using Vitarish.Clinic.Application.Research;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.E2e.Infrastructure.Fixtures;

internal sealed class E2eResearchDecisionProvider(IRequestContext context, ITenantApprovalDocument approvalDocument) : IResearchDecisionProvider, IBoundedFileReadAuthority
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

        if (IsPublicationDecision(scope.Operation))
        {
            throw new ArgumentException("Publication approvals must be written to the tenant document.", nameof(scope));
        }

        var decision = new ResearchDecision(scope, status, Source, Guid.NewGuid().ToString("N"), null, scenario);
        enrolled[scope] = (decision, fileId);
    }

    public async Task EnrollApprovalAsync(
        ResearchDecisionScope scope, ResearchDecisionStatus status, string scenario, CancellationToken cancellationToken)
    {
        if (!IsPublicationDecision(scope.Operation) || !Owns(scope, RunResearchBackfill.BackgroundResource))
        {
            throw new UnauthorizedAccessException();
        }

        Guid practice = Guid.Parse(scope.PracticeId);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            string? before = await approvalDocument.ReadAsync(practice, cancellationToken);
            var document = Decode(before);
            var previous = document.Decisions.SingleOrDefault(decision => decision.Scope == scope);
            if (previous?.Status == status && previous.SyntheticScenario == scenario)
            {
                return;
            }

            var decision = new ResearchDecision(scope, status, Source, Guid.NewGuid().ToString("N"), null, scenario);
            if (previous is null)
            {
                decision = decision with { CorrelationReference = InitialReference(decision) };
            }

            var updated = new E2eTenantApprovals(1, [.. document.Decisions.Where(item => item.Scope != scope), decision]);
            string json = JsonSerializer.Serialize(updated, E2eTenantApprovalsJsonContext.Default.E2eTenantApprovals);
            if (await approvalDocument.TryReplaceAsync(practice, before, json, cancellationToken))
            {
                return;
            }
        }

        throw new InvalidOperationException("The fixture tenant approval document changed during enrollment.");
    }

    public async Task<ResearchDecision> ResolveAsync(ResearchDecisionScope scope, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ResearchDecision? decision = null;
        if (IsPublicationDecision(scope.Operation) &&
            (Owns(scope, RunResearchBackfill.BackgroundResource) || Owns(scope, ResearchReleaseValidity.BackgroundResource) ||
             (scope.Operation == ResearchDecisionOperation.AdjudicateCase && Owns(scope, ResearchReviewPermission.BackgroundResource))))
        {
            var document = Decode(await approvalDocument.ReadAsync(Guid.Parse(scope.PracticeId), cancellationToken));
            decision = document.Decisions.SingleOrDefault(item => item.Scope == scope);
        }
        else if (Owns(scope, RunResearchBackfill.BackgroundResource) && enrolled.TryGetValue(scope, out var grant))
        {
            decision = grant.Decision;
        }

        return decision ??
            new ResearchDecision(scope, ResearchDecisionStatus.Unavailable, Source, UnconfiguredReference, null, null);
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
    private static E2eTenantApprovals Decode(string? json) => json is null
        ? new(1, [])
        : JsonSerializer.Deserialize(json, E2eTenantApprovalsJsonContext.Default.E2eTenantApprovals) is { Version: 1 } document
            ? document
            : throw new InvalidOperationException("The tenant approval document version is unsupported.");

    private static string InitialReference(ResearchDecision decision)
    {
        var scope = decision.Scope;
        string identity = FormattableString.Invariant(
            $"{scope.PracticeId}/{scope.Operation}/{scope.SubjectId}/{scope.Revision}/{decision.Status}/{decision.SyntheticScenario}");
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }
}

internal sealed record E2eTenantApprovals(int Version, ResearchDecision[] Decisions);

[JsonSerializable(typeof(E2eTenantApprovals))]
internal sealed partial class E2eTenantApprovalsJsonContext : JsonSerializerContext;
