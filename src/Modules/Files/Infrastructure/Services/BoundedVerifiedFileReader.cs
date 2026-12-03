using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Vitarish.Audit.Domain;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Files.Domain.Entities;
using Vitarish.Files.Domain.Models;
using Vitarish.Files.Infrastructure.Data;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Files.Infrastructure.Services;

public sealed class BoundedVerifiedFileReader(
    FilesDbContext db,
    IRequestContext context,
    IEnumerable<IBoundedFileReadAuthority> authorities,
    IObjectStorageService storage,
    IFileTransferAudit audit) : IBoundedVerifiedFileReader
{
    private const int MaximumContentBytes = 8 * 1024 * 1024;

    public async Task<BoundedFileReadResult> ReadAsync(
        Guid fileId, string expectedContentType, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? tenantId = context.TenantId;
        if (context.Authority != TenantBackgroundExecutor.BackgroundAuthority ||
            context.User is not null || context.UserId is not null ||
            string.IsNullOrWhiteSpace(tenantId) || fileId == Guid.Empty)
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unavailable);
        }

        IBoundedFileReadAuthority[] configured = authorities.Take(2).ToArray();
        if (configured.Length != 1 || !await configured[0].AllowsAsync(tenantId, fileId, cancellationToken))
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unavailable);
        }

        if (!FileTransferPolicy.TryNormalizeContentType(expectedContentType, out string contentType))
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unsupported);
        }

        var owned = from file in db.Files.AsNoTracking()
                    join record in db.FileIntegrityRecords on file.Id equals record.FileInformationId
                    where file.Id == fileId && file.TenantId == tenantId && record.TenantId == tenantId &&
                        record.State == FileIntegrityState.Verified
                    select new { File = file, Integrity = record };

        var selected = await owned.AsTracking().SingleOrDefaultAsync(cancellationToken);
        if (selected is null)
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unavailable);
        }

        FileIntegrityRecord integrity = selected.Integrity;
        if (integrity.ContentLength > MaximumContentBytes || selected.File.Size > MaximumContentBytes)
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.TooLarge);
        }

        if (!string.Equals(integrity.ContentType, contentType, StringComparison.Ordinal))
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unsupported);
        }

        if (integrity.ContentLength < 0 || selected.File.Size != integrity.ContentLength ||
            !FileTransferPolicy.TryNormalizeContentType(selected.File.ContentType, out string persistedContentType) ||
            persistedContentType != contentType ||
            !FileIntegrityService.ChecksumMatches(integrity.Digest, selected.File.Checksum) ||
            !await storage.ExistsAsync(integrity.ObjectKey, cancellationToken))
        {
            return await QuarantineAsync(integrity, cancellationToken);
        }

        ObjectMetadata metadata = await storage.GetMetadataAsync(integrity.ObjectKey, cancellationToken);
        if (metadata.Size != integrity.ContentLength ||
            !FileTransferPolicy.TryNormalizeContentType(metadata.ContentType, out string objectContentType) ||
            objectContentType != contentType)
        {
            return await QuarantineAsync(integrity, cancellationToken);
        }

        if (!await configured[0].AllowsAsync(tenantId, fileId, cancellationToken))
        {
            return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unavailable);
        }

        byte[] bytes = new byte[checked((int)integrity.ContentLength)];
        bool handedOff = false;
        try
        {
            await using Stream stream = await storage.DownloadAsync(integrity.ObjectKey, cancellationToken);
            if (!await ReadExactlyAsync(stream, bytes, cancellationToken) ||
                !FileIntegrityService.ChecksumMatches(integrity.Digest, Convert.ToHexString(SHA256.HashData(bytes))))
            {
                return await QuarantineAsync(integrity, cancellationToken);
            }

            if (!await configured[0].AllowsAsync(tenantId, fileId, cancellationToken) ||
                !await owned.AsNoTracking().AnyAsync(row =>
                row.Integrity.Digest == integrity.Digest && row.Integrity.ObjectKey == integrity.ObjectKey &&
                row.Integrity.ContentLength == integrity.ContentLength && row.Integrity.ContentType == contentType &&
                row.File.Checksum == selected.File.Checksum && row.File.Size == integrity.ContentLength,
                cancellationToken))
            {
                return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.Unavailable);
            }

            await audit.RecordExportAsync(fileId, null, integrity.ContentLength, SecurityAuditOutcome.Succeeded,
                null, cancellationToken);
            var result = new BoundedFileReadResult.Content(bytes, contentType);
            handedOff = true;
            return result;
        }
        finally
        {
            if (!handedOff)
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
    }

    private async Task<BoundedFileReadResult> QuarantineAsync(
        FileIntegrityRecord record, CancellationToken cancellationToken)
    {
        record.MarkUnavailable();
        await db.SaveChangesAsync(cancellationToken);
        await audit.RecordIntegrityVerificationAsync(record.FileInformationId, SecurityAuditOutcome.Denied,
            SecurityAuditReasonCatalog.IntegrityValidationFailed, cancellationToken);
        return new BoundedFileReadResult.Blocked(BoundedFileReadStatus.IntegrityFailed);
    }

    private static async Task<bool> ReadExactlyAsync(Stream stream, byte[] bytes, CancellationToken cancellationToken)
    {
        byte[] extra = new byte[1];
        try
        {
            await stream.ReadExactlyAsync(bytes, cancellationToken);
            return await stream.ReadAsync(extra, cancellationToken) == 0;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(extra);
        }
    }
}
