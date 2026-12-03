using System.Security.Cryptography;

namespace Vitarish.Files.Application.Abstractions;

/// <summary>The owning application grants one specific bounded read for its current trusted operation.</summary>
public interface IBoundedFileReadAuthority
{
    Task<bool> AllowsAsync(string tenantId, Guid fileId, CancellationToken cancellationToken);
}

public enum BoundedFileReadStatus
{
    Unavailable,
    Unsupported,
    TooLarge,
    IntegrityFailed
}

public abstract class BoundedFileReadResult
{
    private BoundedFileReadResult() { }

    public sealed class Blocked(BoundedFileReadStatus status) : BoundedFileReadResult
    {
        public BoundedFileReadStatus Status { get; } = status;
    }

    public sealed class Content(byte[] bytes, string contentType) : BoundedFileReadResult, IDisposable
    {
        public ReadOnlyMemory<byte> Bytes => bytes;
        public string ContentType { get; } = contentType;

        public Stream OpenRead() => new MemoryStream(bytes, writable: false);

        public void Dispose() => CryptographicOperations.ZeroMemory(bytes);
    }
}

public interface IBoundedVerifiedFileReader
{
    /// <summary>
    /// Reads an internal, authorized file for a server workload. The caller disposes the content result.
    /// </summary>
    Task<BoundedFileReadResult> ReadAsync(
        Guid fileId, string expectedContentType, CancellationToken cancellationToken);
}
