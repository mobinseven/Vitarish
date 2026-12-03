using System.IO.Compression;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Files.Domain.Entities;
using Vitarish.Files.Domain.Models;
using Vitarish.Files.Infrastructure.Data;
using Vitarish.Sea.Domain.Entities;
using Vitarish.Sea.Domain.Enums;
using Vitarish.Sea.Infrastructure.Data;

namespace Vitarish.E2e.Infrastructure.Fixtures;

internal static class E2eResearchAttachment
{
    public const string Text = "Synthetic stored attachment evidence.";
    public static readonly Guid FileId = new("8a5a649a-955e-4986-8aa9-dade398bcd42");
    public static readonly Guid AttachmentId = new("f795bbed-4a18-4a19-8958-750330fcae40");
    private static readonly Guid ProcedureId = new("ceb98269-5476-4750-a709-9ba1132eda66");
    private static readonly Guid EventId = new("eeb5f2a2-5c31-43dc-b0a2-ceb373d14479");

    public static async Task SeedAsync(
        IServiceProvider services, string practiceId, Guid patientId, CancellationToken cancellationToken)
    {
        FilesDbContext files = services.GetRequiredService<FilesDbContext>();
        SeaDbContext sea = services.GetRequiredService<SeaDbContext>();
        if (await sea.Attachments.AnyAsync(attachment => attachment.Id == AttachmentId, cancellationToken))
        {
            return;
        }

        using var bytes = new MemoryStream();
        using (var archive = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry document = archive.CreateEntry("word/document.xml");
            document.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            using var writer = new StreamWriter(document.Open());
            await writer.WriteAsync($"""
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body><w:p><w:r><w:t>{Text}</w:t></w:r></w:p></w:body>
                </w:document>
                """);
        }

        const string contentType = FileTransferPolicy.WordDocumentContentType;
        byte[] digest = SHA256.HashData(bytes.GetBuffer().AsSpan(0, checked((int)bytes.Length)));
        var file = new FileInformationReadDto
        {
            Id = FileId,
            Owner = practiceId,
            ContentType = contentType,
            Checksum = Convert.ToHexString(digest),
            Metadata = new FileMetadata { Size = bytes.Length }
        };
        files.Set<FileInformation>().Add(new FileInformation
        {
            Id = FileId,
            Owner = practiceId,
            ContentType = contentType,
            Checksum = file.Checksum,
            Metadata = file.MetadataJson
        });
        await files.SaveChangesAsync(cancellationToken);

        var integrity = services.GetRequiredService<IFileIntegrityService>();
        var pending = await integrity.BeginEnrollmentAsync(file, bytes.Length, contentType, cancellationToken);
        var storage = services.GetRequiredService<IObjectStorageService>();
        bytes.Position = 0;
        await storage.UploadAsync(pending.ObjectKey ?? throw new InvalidOperationException(),
            contentType, bytes, bytes.Length, cancellationToken);
        if (!(await integrity.VerifyAsync(file, cancellationToken)).IsVerified)
        {
            throw new InvalidOperationException("Synthetic attachment integrity enrollment failed.");
        }

        var procedure = new Procedure { Id = ProcedureId, ProjectId = patientId, Name = "Research fixture" };
        var item = new Event(patientId, ProcedureId, null) { Id = EventId, Title = "Research fixture document" };
        var attachment = new Attachment
        {
            Id = AttachmentId,
            EventId = EventId,
            Kind = AttachmentKind.File,
            Content = FileId.ToString("D"),
            ContentType = contentType,
            Size = bytes.Length,
            FileName = "research-fixture.docx"
        };
        sea.AddRange(procedure, item, attachment);
        await sea.SaveChangesAsync(cancellationToken);
    }
}
