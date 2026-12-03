using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Vitarish.Audit.Application;
using Vitarish.Audit.Domain;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Requests.Domain.Entities;
using Vitarish.Sea.Application.Abstractions;
using Vitarish.Sea.Domain.Entities;
using Vitarish.Sea.Domain.Enums;
using Vitarish.Sea.Domain.Models;
using Vitarish.Sea.Infrastructure.Data;
using Vitarish.Sea.Infrastructure.BackgroundJobs;
using Vitarish.Sea.Infrastructure.Services;
using Vitarish.Modules.Base.Core.BackgroundJobs;

namespace Vitarish.Sea.Tests;

public sealed class AttachmentIntegrityPersistenceTests
{
    private const string TenantId = "tenant-a";

    [Fact]
    public async Task SaveChanges_enrolls_a_verified_record_with_the_canonical_digest()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        Attachment attachment = CreateAttachment();

        await using SeaDbContext context = CreateContext(databaseName, withIntegrityInterceptor: true);
        _ = await context.Attachments.AddAsync(attachment);
        _ = await context.SaveChangesAsync();

        AttachmentIntegrityRecord record = await context.Set<AttachmentIntegrityRecord>().SingleAsync();
        record.AttachmentId.Should().Be(attachment.Id);
        record.TenantId.Should().Be(TenantId);
        record.Digest.Should().Be(AttachmentIntegrityProjection.ComputeDigest(attachment));
        record.State.Should().Be(AttachmentIntegrityState.Verified);
        record.VerifiedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task SaveChanges_rejects_a_mutation_after_stored_content_changes_outside_its_integrity_record()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        Attachment attachment = CreateAttachment();
        await using (SeaDbContext enrolled = CreateContext(databaseName, withIntegrityInterceptor: true))
        {
            _ = await enrolled.Attachments.AddAsync(attachment);
            _ = await enrolled.SaveChangesAsync();
        }

        await using (SeaDbContext tampered = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            Attachment stored = await tampered.Attachments.SingleAsync();
            stored.Content = "tampered attachment text";
            _ = await tampered.SaveChangesAsync();
        }

        await using SeaDbContext protectedContext = CreateContext(databaseName, withIntegrityInterceptor: true);
        Attachment protectedAttachment = await protectedContext.Attachments.SingleAsync();
        protectedAttachment.Content = "requested attachment change";

        Func<Task> save = () => protectedContext.SaveChangesAsync();
        await save.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Attachment integrity is unavailable.");
    }

    [Fact]
    public async Task SaveChanges_rejects_a_legacy_attachment_without_an_integrity_record()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using (SeaDbContext legacy = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            _ = await legacy.Attachments.AddAsync(CreateAttachment());
            _ = await legacy.SaveChangesAsync();
        }

        await using SeaDbContext protectedContext = CreateContext(databaseName, withIntegrityInterceptor: true);
        Attachment attachment = await protectedContext.Attachments.IgnoreQueryFilters().SingleAsync();
        attachment.Content = "requested attachment change";

        Func<Task> save = () => protectedContext.SaveChangesAsync();
        await save.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Attachment integrity is unavailable.");
    }

    [Fact]
    public async Task VerificationProcessor_enrolls_a_legacy_attachment_and_audits_success()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using (SeaDbContext legacy = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            _ = await legacy.Attachments.AddAsync(CreateAttachment());
            _ = await legacy.SaveChangesAsync();
        }

        TestRequestContext requestContext = new();
        TestAuditWriter auditWriter = new();
        await using SeaDbContext context = CreateContext(databaseName, withIntegrityInterceptor: false);
        AttachmentIntegrityVerificationTenantProcessor processor = new(context, auditWriter, requestContext, NullLogger<AttachmentIntegrityVerificationTenantProcessor>.Instance);

        await processor.ProcessAsync(CancellationToken.None);

        AttachmentIntegrityRecord record = await context.Set<AttachmentIntegrityRecord>().SingleAsync();
        record.State.Should().Be(AttachmentIntegrityState.Verified);
        auditWriter.Events.Should().ContainSingle(eventItem => eventItem.Outcome == SecurityAuditOutcome.Succeeded);
    }

    [Fact]
    public async Task QueryFilter_hides_a_legacy_attachment_until_integrity_enrollment()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using (SeaDbContext legacy = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            _ = await legacy.Attachments.AddAsync(CreateAttachment());
            _ = await legacy.SaveChangesAsync();
        }

        await using SeaDbContext context = CreateContext(databaseName, withIntegrityInterceptor: false);
        (await context.Attachments.ToListAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task VerificationProcessor_quarantines_changed_attachment_and_audits_failure()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        Attachment attachment = CreateAttachment();
        await using (SeaDbContext enrolled = CreateContext(databaseName, withIntegrityInterceptor: true))
        {
            _ = await enrolled.Attachments.AddAsync(attachment);
            _ = await enrolled.SaveChangesAsync();
        }

        await using (SeaDbContext tampered = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            (await tampered.Attachments.SingleAsync()).Content = "tampered attachment text";
            _ = await tampered.SaveChangesAsync();
        }

        TestRequestContext requestContext = new();
        TestAuditWriter auditWriter = new();
        await using SeaDbContext context = CreateContext(databaseName, withIntegrityInterceptor: false);
        AttachmentIntegrityVerificationTenantProcessor processor = new(context, auditWriter, requestContext, NullLogger<AttachmentIntegrityVerificationTenantProcessor>.Instance);

        await processor.ProcessAsync(CancellationToken.None);

        AttachmentIntegrityRecord record = await context.Set<AttachmentIntegrityRecord>().SingleAsync();
        record.State.Should().Be(AttachmentIntegrityState.Unavailable);
        auditWriter.Events.Should().ContainSingle(eventItem => eventItem.Outcome == SecurityAuditOutcome.Failed);
    }

    [Fact]
    public async Task VerificationProcessor_quarantines_a_missing_expected_attachment_and_audits_failure()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        Attachment attachment = CreateAttachment();
        await using (SeaDbContext enrolled = CreateContext(databaseName, withIntegrityInterceptor: true))
        {
            _ = await enrolled.Attachments.AddAsync(attachment);
            _ = await enrolled.SaveChangesAsync();
        }

        await using (SeaDbContext bypassedDeletion = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            bypassedDeletion.Remove(await bypassedDeletion.Attachments.IgnoreQueryFilters().SingleAsync());
            _ = await bypassedDeletion.SaveChangesAsync();
        }

        TestRequestContext requestContext = new();
        TestAuditWriter auditWriter = new();
        await using SeaDbContext context = CreateContext(databaseName, withIntegrityInterceptor: false);
        AttachmentIntegrityVerificationTenantProcessor processor = new(context, auditWriter, requestContext, NullLogger<AttachmentIntegrityVerificationTenantProcessor>.Instance);

        await processor.ProcessAsync(CancellationToken.None);

        AttachmentIntegrityRecord record = await context.Set<AttachmentIntegrityRecord>().SingleAsync();
        record.State.Should().Be(AttachmentIntegrityState.Unavailable);
        auditWriter.Events.Should().ContainSingle(eventItem => eventItem.Outcome == SecurityAuditOutcome.Failed);
    }

    [Fact]
    public async Task Authorized_attachment_deletion_removes_its_integrity_record()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        Attachment attachment = CreateAttachment();
        await using SeaDbContext context = CreateContext(databaseName, withIntegrityInterceptor: true);
        _ = await context.Attachments.AddAsync(attachment);
        _ = await context.SaveChangesAsync();

        context.Remove(attachment);
        _ = await context.SaveChangesAsync();

        (await context.Set<AttachmentIntegrityRecord>().IgnoreQueryFilters().ToListAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Source_journal_tracks_writes_and_deletes_with_tenant_scoped_identifiers()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        var project = new Project { Id = Guid.NewGuid(), Name = "synthetic chart" };

        await using (SeaDbContext writer = CreateContext(databaseName, withIntegrityInterceptor: true))
        {
            writer.Projects.Add(project);
            await writer.SaveChangesAsync();
            project.Description = "synthetic correction";
            await writer.SaveChangesAsync();
            writer.Projects.Remove(project);
            await writer.SaveChangesAsync();
        }

        await using SeaDbContext sameTenant = CreateContext(databaseName, withIntegrityInterceptor: true);
        SeaSourceChange[] changes = await sameTenant.SourceChanges.OrderBy(change => change.Sequence).ToArrayAsync();
        changes.Select(change => change.SourceId).Should().Equal(project.Id, project.Id, project.Id);
        changes.Select(change => change.SourceKind).Should().OnlyContain(kind => kind == SeaSourceKind.Project);
        changes.Select(change => change.Removed).Should().Equal(false, false, true);

        await using SeaDbContext otherTenant = CreateContext(databaseName, withIntegrityInterceptor: true, "tenant-b");
        (await otherTenant.SourceChanges.ToArrayAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Failed_source_mutation_adds_no_journal_row()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using (SeaDbContext legacy = CreateContext(databaseName, withIntegrityInterceptor: false))
        {
            legacy.Attachments.Add(CreateAttachment());
            await legacy.SaveChangesAsync();
        }

        await using SeaDbContext writer = CreateContext(databaseName, withIntegrityInterceptor: true);
        Attachment source = await writer.Attachments.IgnoreQueryFilters().SingleAsync();
        source.Content = "unverified replacement";
        Func<Task> save = () => writer.SaveChangesAsync();

        await save.Should().ThrowAsync<InvalidOperationException>();
        (await writer.SourceChanges.AsNoTracking().ToArrayAsync()).Should().ContainSingle(change => change.SourceId == source.Id);
        writer.ChangeTracker.Entries<SeaSourceChange>().Should().BeEmpty();
    }

    [Fact]
    public async Task Source_inventory_pages_active_projects_and_tracks_later_writes()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using SeaDbContext db = CreateContext(databaseName, withIntegrityInterceptor: false);
        var first = new Project { Id = Guid.Parse("00000000-0000-0000-0000-000000000001") };
        var second = new Project { Id = Guid.Parse("00000000-0000-0000-0000-000000000002") };
        db.Projects.AddRange(first, second, new Project { Template = true });
        await db.SaveChangesAsync();
        var background = new TestRequestContext(authority: TenantBackgroundExecutor.BackgroundAuthority);
        var inventory = new SeaSourceInventory(db, background);

        var visible = await inventory.ReadSourcesAsync(SeaSourceKind.Project, null, 1, CancellationToken.None);
        visible.Should().Equal(new SeaSourceLocator(SeaSourceKind.Project, first.Id, first.Id));
        visible = await inventory.ReadSourcesAsync(SeaSourceKind.Project, first.Id, 10, CancellationToken.None);
        visible.Should().Equal(new SeaSourceLocator(SeaSourceKind.Project, second.Id, second.Id));

        SeaSourceJournalWatermark captured = await inventory.ReadWatermarkAsync(CancellationToken.None);
        second.Description = "synthetic update";
        await db.SaveChangesAsync();

        var entries = await inventory.ReadChangesAsync(0, captured, 10, CancellationToken.None);
        entries.Should().HaveCount(3);
        Func<Task> readWithForeignWatermark = () => inventory.ReadChangesAsync(
            0, captured with { TenantId = "tenant-b" }, 10, CancellationToken.None);
        await readWithForeignWatermark.Should().ThrowAsync<UnauthorizedAccessException>();
        entries.Should().OnlyContain(entry => entry.Sequence <= captured.HighestSequence);
        (await inventory.ReadWatermarkAsync(CancellationToken.None)).CommittedCount.Should().Be(4);
    }

    [Fact]
    public async Task Source_inventory_denies_an_ordinary_request_context()
    {
        await using SeaDbContext db = CreateContext(Guid.NewGuid().ToString("N"), withIntegrityInterceptor: false);
        var inventory = new SeaSourceInventory(db, new TestRequestContext());

        Func<Task> read = () => inventory.ReadSourcesAsync(SeaSourceKind.Project, null, 1, CancellationToken.None);
        await read.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task Attachment_discovery_includes_unverified_local_sources_and_excludes_foreign_relations()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using SeaDbContext local = CreateContext(databaseName, withIntegrityInterceptor: false);
        await using SeaDbContext foreign = CreateContext(databaseName, withIntegrityInterceptor: false, "tenant-b");
        var project = new Project { Id = Guid.NewGuid() };
        var procedure = new Procedure { Id = Guid.NewGuid(), ProjectId = project.Id };
        var localEvent = new Event(project.Id, procedure.Id, null);
        var foreignEvent = new Event(project.Id, procedure.Id, null);
        var localAttachment = new Attachment { Id = Guid.NewGuid(), EventId = localEvent.Id };
        var crossTenantAttachment = new Attachment { Id = Guid.NewGuid(), EventId = foreignEvent.Id };
        local.AddRange(project, procedure, localEvent, localAttachment, crossTenantAttachment);
        foreign.Add(foreignEvent);
        await local.SaveChangesAsync();
        await foreign.SaveChangesAsync();
        var background = new TestRequestContext(authority: TenantBackgroundExecutor.BackgroundAuthority);
        var inventory = new SeaSourceInventory(local, background);

        var visible = await inventory.ReadSourcesAsync(SeaSourceKind.Attachment, null, 10, CancellationToken.None);

        visible.Should().Equal(new SeaSourceLocator(SeaSourceKind.Attachment, localAttachment.Id, project.Id));
    }

    [Fact]
    public async Task Approved_source_read_rechecks_revision_and_patient_relationship()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        await using SeaDbContext db = CreateContext(databaseName, withIntegrityInterceptor: false);
        var project = new Project { Id = Guid.NewGuid() };
        var procedure = new Procedure { Id = Guid.NewGuid(), ProjectId = project.Id };
        var item = new Event(project.Id, procedure.Id, null) { Description = "synthetic initial note" };
        db.AddRange(project, procedure, item);
        await db.SaveChangesAsync();
        var background = new TestRequestContext(authority: TenantBackgroundExecutor.BackgroundAuthority);
        var inventory = new SeaSourceInventory(db, background);
        var locator = new SeaSourceLocator(SeaSourceKind.Event, item.Id, project.Id);
        var approved = await inventory.ReadWatermarkAsync(CancellationToken.None);

        var before = await inventory.ReadApprovedSourceAsync(locator, approved, CancellationToken.None);
        before.Should().Be(new SeaSourceBody.EventDescription(procedure.Id, item.Description));
        (await inventory.ReadApprovedSourceAsync(locator with { ProjectId = Guid.NewGuid() }, approved,
            CancellationToken.None)).Should().BeNull();

        item.Description = "synthetic revised note";
        await db.SaveChangesAsync();
        (await inventory.ReadApprovedSourceAsync(locator, approved, CancellationToken.None)).Should().BeNull();
    }

    [Fact]
    public async Task ResearchAttachmentRequiresTheCurrentDigestAndPatientRelationship()
    {
        string databaseName = Guid.NewGuid().ToString("N");
        var project = new Project { Id = Guid.NewGuid() };
        var procedure = new Procedure { Id = Guid.NewGuid(), ProjectId = project.Id };
        var item = new Event(project.Id, procedure.Id, null);
        var attachment = new Attachment
        {
            Id = Guid.NewGuid(),
            EventId = item.Id,
            Kind = AttachmentKind.Text,
            Content = "synthetic evidence",
            ContentType = "text/plain"
        };

        await using (SeaDbContext enrolled = CreateContext(databaseName, withIntegrityInterceptor: true))
        {
            enrolled.AddRange(project, procedure, item, attachment);
            await enrolled.SaveChangesAsync();
        }

        await using SeaDbContext db = CreateContext(databaseName, withIntegrityInterceptor: false);
        var background = new TestRequestContext(authority: TenantBackgroundExecutor.BackgroundAuthority);
        var inventory = new SeaSourceInventory(db, background);
        var locator = new SeaSourceLocator(SeaSourceKind.Attachment, attachment.Id, project.Id);
        var captured = await inventory.ReadWatermarkAsync(CancellationToken.None);
        (await inventory.ReadApprovedSourceAsync(locator, captured, CancellationToken.None))
            .Should().Be(new SeaSourceBody.InlineAttachment(attachment.Content, attachment.ContentType));
        (await inventory.ReadApprovedSourceAsync(locator with { ProjectId = Guid.NewGuid() }, captured,
            CancellationToken.None)).Should().BeNull();

        Attachment tampered = await db.Attachments.SingleAsync();
        tampered.Content = "synthetic tampering";
        await db.SaveChangesAsync();
        var afterTampering = await inventory.ReadWatermarkAsync(CancellationToken.None);
        (await inventory.ReadApprovedSourceAsync(locator, afterTampering, CancellationToken.None))
            .Should().Be(new SeaSourceBody.UnreadableAttachment(SeaAttachmentReadFailure.Integrity));
    }

    private static SeaDbContext CreateContext(
        string databaseName, bool withIntegrityInterceptor, string tenantId = TenantId)
    {
        TestRequestContext requestContext = new(tenantId);
        List<IInterceptor> interceptors = withIntegrityInterceptor
            ? [new SeaAttachmentIntegrityInterceptor(requestContext)]
            : [];
        DbContextOptions<SeaDbContext> options = new DbContextOptionsBuilder<SeaDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        return new SeaDbContext(options, interceptors, requestContext, new HttpContextAccessor());
    }

    private static Attachment CreateAttachment()
    {
        Attachment attachment = Attachment.Create(
            Guid.Parse("8a1b21cf-7afd-4ff8-95ae-768b2fb7a0c8"),
            "attachment text",
            "text/plain",
            "thumbnail reference",
            15,
            AttachmentKind.File,
            "report.txt").EnsureValue();
        attachment.Id = Guid.NewGuid();
        return attachment;
    }

    private sealed class TestRequestContext(
        string tenantId = AttachmentIntegrityPersistenceTests.TenantId,
        string authority = "test") : IRequestContext
    {
        public string Authority => authority;
        public string? ClientId => null;
        public string? OwnerId => null;
        public string? UserId => null;
        public string? TenantId => tenantId;
        public string? ResourceId => null;
        public string? TraceId => null;
        public string? RequestId => null;
        public string? AdditionalInfo => null;
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Request GetRequest() => new() { TenantId = TenantId };
    }

    private sealed class TestAuditWriter : ISecurityAuditWriter
    {
        public List<SecurityAuditEvent> Events { get; } = [];

        public Task<SecurityAuditWriteResult> WriteAsync(SecurityAuditEvent auditEvent, CancellationToken cancellationToken)
        {
            Events.Add(auditEvent);
            return Task.FromResult(SecurityAuditWriteResult.Recorded);
        }
    }
}
