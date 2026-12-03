using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Requests.Domain.Entities;
using Vitarish.Sea.Application.Search;
using Vitarish.Sea.Domain.Entities;
using Vitarish.Sea.Domain.Enums;
using Vitarish.Sea.Infrastructure.Data;
using Vitarish.Sea.Infrastructure.SearchProviders;
using Vitarish.Search.Domain.Models;

namespace Vitarish.Sea.Tests.SearchProviders;

public sealed class SeaAttachmentsSearchProviderTests
{
    private const string TenantId = "tenant-a";

    [Fact]
    public async Task A_text_note_is_indexed_with_its_step_procedure_and_patient_project()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        Guid projectId = Guid.NewGuid();
        Guid procedureId = Guid.NewGuid();
        Event step = new(projectId, procedureId, null) { Title = "Follow-up", Description = "" };
        Attachment note = Note(step.Id, "Fever resolved by day 7.", "text/plain");
        Attachment image = Note(step.Id, Guid.NewGuid().ToString(), "image/png");
        Attachment orphan = Note(Guid.NewGuid(), "A note whose step is gone.", "text/plain");
        await using (SeaDbContext seed = CreateContext(databaseName, withIntegrityInterceptor: true))
        {
            _ = await seed.Events.AddAsync(step);
            await seed.Attachments.AddRangeAsync(note, image, orphan);
            _ = await seed.SaveChangesAsync();
        }

        await using SeaDbContext context = CreateContext(databaseName);
        IReadOnlyList<SearchDocument> documents = await new SeaAttachmentsSearchProvider(context, new TestRequestContext())
            .GetDocumentsAsync(CancellationToken.None);

        SearchDocument document = documents.Should().ContainSingle().Subject;
        document.Id.Should().Be(note.Id.ToString());
        document.Body.Should().Be("Fever resolved by day 7.");
        document.TenantId.Should().Be(TenantId);
        document.Metadata.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            [SeaSearchIndexes.EventIdMetadata] = step.Id,
            [SeaSearchIndexes.ProjectIdMetadata] = projectId,
            [SeaSearchIndexes.ProcedureIdMetadata] = procedureId
        });
    }

    private static Attachment Note(Guid eventId, string content, string contentType)
    {
        Attachment attachment = Attachment.Create(eventId, content, contentType, null, content.Length, AttachmentKind.Text, null).EnsureValue();
        attachment.Id = Guid.NewGuid();
        return attachment;
    }

    /// <summary>Saving through the integrity interceptor enrolls each note, as production writes do; only enrolled notes are readable.</summary>
    private static SeaDbContext CreateContext(string databaseName, bool withIntegrityInterceptor = false)
    {
        TestRequestContext requestContext = new();
        List<IInterceptor> interceptors = withIntegrityInterceptor ? [new SeaAttachmentIntegrityInterceptor(requestContext)] : [];
        DbContextOptions<SeaDbContext> options = new DbContextOptionsBuilder<SeaDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        return new SeaDbContext(options, interceptors, requestContext, new HttpContextAccessor());
    }

    private sealed class TestRequestContext : IRequestContext
    {
        public string Authority => "test";
        public string? ClientId => null;
        public string? OwnerId => null;
        public string? UserId => null;
        public string? TenantId => SeaAttachmentsSearchProviderTests.TenantId;
        public string? ResourceId => null;
        public string? TraceId => null;
        public string? RequestId => null;
        public string? AdditionalInfo => null;
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Request GetRequest() => new() { TenantId = TenantId };
    }
}
