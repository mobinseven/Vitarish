using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Parties.Application.Abstractions;
using Vitarish.Parties.Infrastructure.Data;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Parties.Infrastructure.Services;

public sealed class TenantApprovalDocument(PartiesDbContext db, IRequestContext request) : ITenantApprovalDocument
{
    internal const string PropertyName = "PrivateApprovals";
    private const int MaximumUtf8Bytes = 1024 * 1024;

    public async Task<string?> ReadAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        RequireTenantWorker(tenantId);
        return await db.Tenants.AsNoTracking().Where(tenant => tenant.Id == tenantId)
            .Select(tenant => EF.Property<string?>(tenant, PropertyName))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> TryReplaceAsync(
        Guid tenantId, string? expectedJson, string json, CancellationToken cancellationToken)
    {
        RequireTenantWorker(tenantId);
        if (Encoding.UTF8.GetByteCount(json) > MaximumUtf8Bytes)
        {
            throw new ArgumentOutOfRangeException(nameof(json));
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("Expected a JSON object.", nameof(json));
        }

        var tenant = await db.Tenants.SingleOrDefaultAsync(row => row.Id == tenantId, cancellationToken);
        if (tenant is null)
        {
            return false;
        }

        var approvals = db.Entry(tenant).Property<string?>(PropertyName);
        approvals.OriginalValue = expectedJson;
        approvals.CurrentValue = json;
        approvals.IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.Entry(tenant).State = EntityState.Detached;
            return false;
        }
    }

    private void RequireTenantWorker(Guid tenantId)
    {
        if (tenantId == Guid.Empty || !Guid.TryParse(request.TenantId, out var current) || current != tenantId ||
            request.Authority != TenantBackgroundExecutor.BackgroundAuthority ||
            request.User is not null || request.UserId is not null)
        {
            throw new UnauthorizedAccessException();
        }
    }
}
