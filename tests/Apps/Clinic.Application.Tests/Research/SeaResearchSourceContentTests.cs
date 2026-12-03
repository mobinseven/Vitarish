using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using System.IO.Compression;
using Vitarish.Files.Domain.Models;
using Moq;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Clinic.Application.Events;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Sea.Application.Abstractions;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Research;

public sealed class SeaResearchSourceContentTests
{
    private static readonly ResearchInventoryWatermark Watermark = new("practice-a", 3, 2);
    private static readonly Guid PatientId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid EventId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid ProcedureId = Guid.Parse("00000000-0000-0000-0000-000000000003");
    private static readonly SeaSourceJournalWatermark SeaWatermark = new(
        Watermark.PracticeId, Watermark.HighestSequence, Watermark.CommittedCount);
    private readonly Mock<ISeaSourceInventory> sea = new(MockBehavior.Strict);
    private readonly Mock<IBoundedVerifiedFileReader> files = new(MockBehavior.Strict);

    [Fact]
    public async Task ChartReadUsesTheClinicOwnedNotesField()
    {
        var patient = new PatientWriteDto { ClinicalNotes = "synthetic chart note" };
        sea.Setup(port => port.ReadApprovedSourceAsync(
            new(SeaSourceKind.Project, PatientId, PatientId), SeaWatermark, CancellationToken.None))
            .ReturnsAsync(new SeaSourceBody.ProjectMetadata(patient.Metadata));

        var content = await new SeaResearchSourceContent(sea.Object, files.Object).ReadVerifiedAsync(
            new(Watermark, new(ResearchSourceKind.Chart, PatientId, PatientId)), CancellationToken.None);

        Assert.Equal(patient.ClinicalNotes, Assert.IsType<ResearchSourceReadResult.Content>(content).Text);
    }

    [Fact]
    public async Task LegacyEventUsesTextWithoutAnInventedObservationDate()
    {
        var result = Assert.IsType<ResearchSourceReadResult.Content>(await ReadEventAsync("legacy note"));
        Assert.Equal("legacy note", result.Text);
        Assert.Null(result.PerformedAt);
    }

    [Fact]
    public async Task ClinicalEventUsesPerformedTimeAndRejectsMismatchedProcedure()
    {
        var performed = new DateTimeOffset(2026, 1, 3, 12, 0, 0, TimeSpan.Zero);
        var content = new ClinicalEventContent(ProcedureId, 1, "visit", "completed", performed,
            "synthetic observations", "unasserted diagnosis", false, null, [], null);

        var valid = Assert.IsType<ResearchSourceReadResult.Content>(
            await ReadEventAsync(ClinicalEventPayload.Serialize(content)));
        Assert.Equal(performed, valid.PerformedAt);
        Assert.Equal(content.Observations, valid.Text);

        var wrong = await ReadEventAsync(ClinicalEventPayload.Serialize(content with { ProcedureId = Guid.NewGuid() }));
        Assert.Equal(new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt), wrong);
    }

    [Theory]
    [InlineData("text/plain; charset=utf-8", true)]
    [InlineData("TEXT/CSV", true)]
    [InlineData("text/html", false)]
    public async Task InlineAttachmentOnlyExposesSupportedText(string contentType, bool supported)
    {
        sea.Setup(port => port.ReadApprovedSourceAsync(
            new(SeaSourceKind.Attachment, EventId, PatientId), SeaWatermark, CancellationToken.None))
            .ReturnsAsync(new SeaSourceBody.InlineAttachment("synthetic text", contentType));

        var content = await new SeaResearchSourceContent(sea.Object, files.Object).ReadVerifiedAsync(
            new(Watermark, new(ResearchSourceKind.Attachment, EventId, PatientId)), CancellationToken.None);

        if (supported)
        {
            Assert.Equal("synthetic text", Assert.IsType<ResearchSourceReadResult.Content>(content).Text);
        }
        else
        {
            Assert.Equal(new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported), content);
        }
    }

    [Fact]
    public async Task StoredDocumentReadsWordBodyInParagraphOrderAndDisposesVerifiedBytes()
    {
        byte[] archive = MakeWordArchive("""
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p><w:r><w:t>First </w:t></w:r><w:r><w:t>paragraph</w:t></w:r></w:p>
                <w:p><w:r><w:t>Second paragraph</w:t></w:r></w:p>
              </w:body>
            </w:document>
            """);
        var result = await ReadStoredDocumentAsync(archive);

        var content = Assert.IsType<ResearchSourceReadResult.Content>(result);
        Assert.Equal($"First paragraph{Environment.NewLine}Second paragraph", content.Text);
        Assert.Equal(new[] { "First paragraph", "Second paragraph" }, content.Passages);
        Assert.All(archive, value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task StoredDocumentRejectsDtdAndDisposesVerifiedBytes()
    {
        byte[] archive = MakeWordArchive("""
            <!DOCTYPE document [<!ENTITY sample "synthetic entity">]>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body><w:p><w:r><w:t>&sample;</w:t></w:r></w:p></w:body>
            </w:document>
            """);

        Assert.Equal(new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt),
            await ReadStoredDocumentAsync(archive));
        Assert.All(archive, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StoredPdfPreservesPageLocationsOrRejectsPartialText(bool secondPageHasText)
    {
        var document = new PdfDocumentBuilder();
        var font = document.AddStandard14Font(Standard14Font.Helvetica);
        document.AddPage(PageSize.A4).AddText("First page", 12, new(20, 20), font);
        var second = document.AddPage(PageSize.A4);
        if (secondPageHasText)
        {
            second.AddText("Second page", 12, new(20, 20), font);
        }

        byte[] bytes = document.Build();
        var result = await ReadStoredDocumentAsync(bytes, FileTransferPolicy.PdfContentType);
        if (secondPageHasText)
        {
            var content = Assert.IsType<ResearchSourceReadResult.Content>(result);
            Assert.Equal(new[] { "First page", "Second page" }, content.Passages.Select(page => page.Trim()));
        }
        else
        {
            Assert.Equal(new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported), result);
        }

        Assert.All(bytes, value => Assert.Equal(0, value));
    }

    private async Task<ResearchSourceReadResult> ReadStoredDocumentAsync(
        byte[] archive, string mediaType = FileTransferPolicy.WordDocumentContentType)
    {
        Guid fileId = Guid.NewGuid();
        sea.Setup(port => port.ReadApprovedSourceAsync(
            new(SeaSourceKind.Attachment, EventId, PatientId), SeaWatermark, CancellationToken.None))
            .ReturnsAsync(new SeaSourceBody.StoredAttachment(fileId, mediaType));
        files.Setup(port => port.ReadAsync(fileId, mediaType, CancellationToken.None))
            .ReturnsAsync(new BoundedFileReadResult.Content(archive, mediaType));

        return await new SeaResearchSourceContent(sea.Object, files.Object).ReadVerifiedAsync(
            new(Watermark, new(ResearchSourceKind.Attachment, EventId, PatientId)), CancellationToken.None);
    }

    private static byte[] MakeWordArchive(string xml)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("word/document.xml").Open());
            writer.Write(xml);
        }

        return stream.ToArray();
    }

    private Task<ResearchSourceReadResult> ReadEventAsync(string description)
    {
        sea.Setup(port => port.ReadApprovedSourceAsync(
            new(SeaSourceKind.Event, EventId, PatientId), SeaWatermark, CancellationToken.None))
            .ReturnsAsync(new SeaSourceBody.EventDescription(ProcedureId, description));
        return new SeaResearchSourceContent(sea.Object, files.Object).ReadVerifiedAsync(
            new(Watermark, new(ResearchSourceKind.Event, EventId, PatientId)), CancellationToken.None);
    }
}
