using System.Security.Cryptography;
using System.Text;
using Vitarish.Audit.Application;
using Vitarish.Audit.Domain;
using Vitarish.Clinic.Application.Research;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

internal sealed class ResearchDecisionAudit(
    ISecurityAuditWriter writer, IRequestContext context, TimeProvider timeProvider) : IResearchDecisionAudit
{
    private const string Boundary = "clinic.research";

    public async Task RecordAsync(ResearchDecision decision, CancellationToken cancellationToken)
    {
        string? run = context.RequestId;
        if (context.Authority != TenantBackgroundExecutor.BackgroundAuthority ||
            context.User is not null || context.UserId is not null ||
            string.IsNullOrWhiteSpace(context.TenantId) || context.TenantId != decision.Scope.PracticeId ||
            string.IsNullOrWhiteSpace(run))
        {
            throw new UnauthorizedAccessException();
        }

        if (!IsAuditIdentifier(decision.Source) || !IsAuditIdentifier(decision.CorrelationReference) ||
            (decision.SyntheticScenario is { } scenario && !IsAuditIdentifier(scenario)))
        {
            throw new InvalidOperationException("Decision provenance is missing or invalid.");
        }

        string scopeHash = Hash($"{decision.Scope.Operation}/{decision.Scope.SubjectId}/{decision.Scope.Revision}");
        string reason = decision.SyntheticScenario is { } fixture
            ? $"{decision.Status}/synthetic/{fixture}"
            : decision.Status.ToString();
        bool allowed = decision.Allows(decision.Scope, timeProvider.GetUtcNow());

        await writer.WriteAsync(new SecurityAuditEvent
        {
            EventName = SecurityAuditEventCatalog.ResearchDecisionEvent,
            EventCategory = SecurityAuditEventCatalog.ManagementCategory,
            Outcome = allowed ? SecurityAuditOutcome.Succeeded : SecurityAuditOutcome.Denied,
            TenantId = context.TenantId,
            Resource = decision.Source,
            ResourceNameHash = scopeHash,
            Operation = SecurityAuditEventCatalog.ResearchDecisionOperation,
            SourceBoundary = Boundary,
            OccurredAt = timeProvider.GetUtcNow().UtcDateTime,
            CorrelationId = decision.CorrelationReference,
            RedactedReason = reason,
            IdempotencyKey = Hash($"{run}/{scopeHash}/{decision.CorrelationReference}/{reason}/{allowed}")
        }, cancellationToken);
    }

    private static bool IsAuditIdentifier(string value) =>
        value.Length is > 0 and <= 96 && value.All(character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
