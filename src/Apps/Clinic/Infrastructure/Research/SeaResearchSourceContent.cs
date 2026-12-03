using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Vitarish.Files.Application.Abstractions;
using Vitarish.Files.Domain.Models;
using System.Text.Json;
using Vitarish.Clinic.Application.Events;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Sea.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

public sealed class SeaResearchSourceContent(ISeaSourceInventory sea, IBoundedVerifiedFileReader files) : IResearchSourceContent
{
    public async Task<ResearchSourceReadResult> ReadVerifiedAsync(
        ResearchSourceRevision source, CancellationToken cancellationToken)
    {
        SeaSourceKind? kind = source.Source.Kind switch
        {
            ResearchSourceKind.Chart => SeaSourceKind.Project,
            ResearchSourceKind.Event => SeaSourceKind.Event,
            ResearchSourceKind.Attachment => SeaSourceKind.Attachment,
            _ => null
        };
        if (kind is null)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported);
        }

        var locator = new SeaSourceLocator(kind.Value, source.Source.Id, source.Source.PatientId);
        var revision = new SeaSourceJournalWatermark(
            source.Watermark.PracticeId, source.Watermark.HighestSequence, source.Watermark.CommittedCount);
        SeaSourceBody? body = await sea.ReadApprovedSourceAsync(locator, revision, cancellationToken);
        return body switch
        {
            SeaSourceBody.ProjectMetadata project => ReadNotes(project),
            SeaSourceBody.EventDescription item => ReadEvent(item),
            SeaSourceBody.InlineAttachment attachment => ReadInlineAttachment(attachment),
            SeaSourceBody.StoredAttachment attachment => await ReadStoredAttachmentAsync(attachment, cancellationToken),
            SeaSourceBody.UnreadableAttachment attachment => new ResearchSourceReadResult.Blocked(attachment.Failure switch
            {
                SeaAttachmentReadFailure.Integrity => ResearchSourceReadStatus.IntegrityFailed,
                SeaAttachmentReadFailure.TooLarge => ResearchSourceReadStatus.TooLarge,
                _ => ResearchSourceReadStatus.Corrupt
            }),
            _ => new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Changed)
        };
    }

    private const string PlainText = "text/plain";
    private const string Csv = "text/csv";
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private async Task<ResearchSourceReadResult> ReadStoredAttachmentAsync(
        SeaSourceBody.StoredAttachment attachment, CancellationToken cancellationToken)
    {
        if (!FileTransferPolicy.TryNormalizeContentType(attachment.ContentType, out string mediaType) ||
            mediaType is not (PlainText or Csv or FileTransferPolicy.WordDocumentContentType or FileTransferPolicy.PdfContentType))
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported);
        }

        BoundedFileReadResult result = await files.ReadAsync(attachment.FileId, mediaType, cancellationToken);
        if (result is not BoundedFileReadResult.Content verified)
        {
            var status = (result as BoundedFileReadResult.Blocked)?.Status switch
            {
                BoundedFileReadStatus.TooLarge => ResearchSourceReadStatus.TooLarge,
                BoundedFileReadStatus.IntegrityFailed => ResearchSourceReadStatus.IntegrityFailed,
                BoundedFileReadStatus.Unsupported => ResearchSourceReadStatus.Unsupported,
                _ => ResearchSourceReadStatus.Unavailable
            };
            return new ResearchSourceReadResult.Blocked(status);
        }

        using (verified)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (verified.ContentType != mediaType)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.IntegrityFailed);
            }

            if (mediaType == FileTransferPolicy.PdfContentType)
            {
                return ReadPdf(verified, cancellationToken);
            }

            if (mediaType == FileTransferPolicy.WordDocumentContentType)
            {
                return ReadDocx(verified, cancellationToken);
            }

            if (verified.Bytes.Length > ClinicalEventPayload.MaximumBytes)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
            }

            try
            {
                return ReadText(StrictUtf8.GetString(verified.Bytes.Span).TrimStart('\uFEFF'));
            }
            catch (DecoderFallbackException)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
            }
        }
    }

    private static ResearchSourceReadResult ReadPdf(
        BoundedFileReadResult.Content verified, CancellationToken cancellationToken)
    {
        const int maximumPages = 128;
        try
        {
            using Stream bytes = verified.OpenRead();
            using var document = PdfDocument.Open(bytes);
            if (document.NumberOfPages > maximumPages)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
            }

            var text = new StringBuilder();
            var pages = new List<string>(document.NumberOfPages);
            for (int pageNumber = 1; pageNumber <= document.NumberOfPages; pageNumber++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string pageText = ContentOrderTextExtractor.GetText(document.GetPage(pageNumber));
                if (string.IsNullOrWhiteSpace(pageText))
                {
                    return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported);
                }

                pages.Add(pageText);
                if (text.Length != 0)
                {
                    text.AppendLine();
                }
                text.Append(pageText);
                if (text.Length > ClinicalEventPayload.MaximumBytes)
                {
                    return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
                }
            }

            var result = ReadText(text.ToString());
            return result is ResearchSourceReadResult.Content content
                ? content with { Passages = pages.AsReadOnly() }
                : result;
        }
        catch (UglyToad.PdfPig.Exceptions.PdfDocumentEncryptedException)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported);
        }
        catch (UglyToad.PdfPig.Core.PdfDocumentFormatException)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
        }
    }

    private static ResearchSourceReadResult ReadDocx(
        BoundedFileReadResult.Content verified, CancellationToken cancellationToken)
    {
        const int maximumDocumentCharacters = 512 * 1024;
        try
        {
            using Stream bytes = verified.OpenRead();
            using var archive = new ZipArchive(bytes, ZipArchiveMode.Read);
            ZipArchiveEntry? body = archive.GetEntry("word/document.xml");
            if (body is null)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
            }
            if (body.Length > maximumDocumentCharacters)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
            }

            using Stream xml = body.Open();
            using XmlReader reader = XmlReader.Create(xml, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                MaxCharactersInDocument = maximumDocumentCharacters
            });
            XDocument document = XDocument.Load(reader);
            XElement? wordBody = document.Root?.Element(Word + "body");
            if (wordBody is null)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
            }

            var text = new StringBuilder();
            var paragraphs = new List<string>();
            foreach (XElement paragraph in wordBody.Descendants(Word + "p"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (text.Length != 0)
                {
                    text.AppendLine();
                }
                string value = string.Concat(paragraph.Descendants(Word + "t").Select(run => run.Value));
                paragraphs.Add(value);
                text.Append(value);

                if (text.Length > ClinicalEventPayload.MaximumBytes)
                {
                    return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
                }
            }

            var result = ReadText(text.ToString());
            return result is ResearchSourceReadResult.Content content
                ? content with { Passages = paragraphs.AsReadOnly() }
                : result;
        }
        catch (InvalidDataException)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
        }
        catch (XmlException)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
        }
    }

    private static ResearchSourceReadResult ReadInlineAttachment(SeaSourceBody.InlineAttachment attachment)
    {
        if (!FileTransferPolicy.TryNormalizeContentType(attachment.ContentType, out string mediaType) ||
            mediaType is not (PlainText or Csv))
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Unsupported);
        }

        return ReadText(attachment.Text);
    }

    private static ResearchSourceReadResult ReadNotes(SeaSourceBody.ProjectMetadata project)
    {
        var patient = new PatientReadDto { Metadata = project.Metadata };
        DateOnly? birthDate = patient.DateOfBirth is { } birth ? DateOnly.FromDateTime(birth) : null;
        return string.IsNullOrWhiteSpace(patient.ClinicalNotes) && birthDate is not null
            ? new ResearchSourceReadResult.Content(string.Empty, BirthDate: birthDate)
            : ReadText(patient.ClinicalNotes, birthDate: birthDate);
    }

    private static ResearchSourceReadResult ReadEvent(SeaSourceBody.EventDescription item)
    {
        if (Encoding.UTF8.GetByteCount(item.Description) > ClinicalEventPayload.MaximumBytes)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
        }

        ReadOnlySpan<char> content = item.Description.AsSpan().TrimStart();
        if (content.IsEmpty || (content[0] != '{' && content[0] != '['))
        {
            return ReadText(item.Description);
        }

        try
        {
            var payload = ClinicalEventPayload.Deserialize(item.Description);
            if (payload is null || payload.ProcedureId != item.ProcedureId || payload.PerformedAt == default)
            {
                return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
            }

            string narrative = string.Join(Environment.NewLine, new[]
            {
                payload.Observations,
                payload.DiagnosisExplicitlyAssertedByClinician ? payload.Diagnosis : null,
                payload.PlanOrFollowUp,
                payload.NarrativeNote
            }.Where(value => !string.IsNullOrWhiteSpace(value)));

            return ReadText(narrative, performedAt: payload.PerformedAt);
        }
        catch (JsonException)
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Corrupt);
        }
    }

    private static ResearchSourceReadResult ReadText(
        string? text, DateTimeOffset? performedAt = null, DateOnly? birthDate = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.Blank);
        }

        return Encoding.UTF8.GetByteCount(text) <= ClinicalEventPayload.MaximumBytes
            ? new ResearchSourceReadResult.Content(text, performedAt, birthDate)
            : new ResearchSourceReadResult.Blocked(ResearchSourceReadStatus.TooLarge);
    }
}
