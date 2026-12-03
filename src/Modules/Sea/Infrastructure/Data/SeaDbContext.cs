using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Text.Json;
using Vitarish.Entities.Server.Infrastructure;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Sea.Infrastructure.Data;

public class SeaDbContext : DbContext, IMultiTenantDbContext
{
    internal const string TenantIdPropertyName = "TenantId";
    private readonly IEnumerable<IInterceptor> _interceptors;
    private readonly IRequestContext _requestContext;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public ITenantInfo? TenantInfo
    {
        get
        {
            string tenantId = _requestContext.TenantId ?? (_httpContextAccessor.HttpContext?.GetTenantId()) ?? throw new InvalidOperationException("Tenant ID can not be recognized.");
            return new TenantInfo
            {
                Id = tenantId,
                Identifier = tenantId,
                Name = tenantId
            };
        }
    }

    public TenantMismatchMode TenantMismatchMode { get; set; } = TenantMismatchMode.Throw;
    public TenantNotSetMode TenantNotSetMode { get; set; } = TenantNotSetMode.Throw;

    private string CurrentTenantId => TenantInfo?.Id ?? throw new InvalidOperationException("Tenant ID can not be recognized.");

    internal DbSet<SeaSourceChange> SourceChanges => Set<SeaSourceChange>();

    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectObject> ProjectObjects => Set<ProjectObject>();
    public DbSet<Procedure> Procedures => Set<Procedure>();
    public DbSet<Event> Events => Set<Event>();
    public DbSet<Attachment> Attachments => Set<Attachment>();
    internal DbSet<AttachmentIntegrityRecord> AttachmentIntegrityRecords => Set<AttachmentIntegrityRecord>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<EventRole> EventRoles => Set<EventRole>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<ProjectUser> ProjectUsers => Set<ProjectUser>();
    public DbSet<ProjectAttachmentView> ProjectAttachmentsView => Set<ProjectAttachmentView>();

    public SeaDbContext(
        DbContextOptions<SeaDbContext> options,
        IEnumerable<IInterceptor> interceptors,
        IRequestContext requestIdentity,
        IHttpContextAccessor httpContextAccessor) : base(options)
    {
        _interceptors = interceptors;
        _requestContext = requestIdentity;
        _httpContextAccessor = httpContextAccessor;

        this.EnforceMultiTenantOnTracking();
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => _ = optionsBuilder
            .AddInterceptors(_interceptors);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        this.EnforceMultiTenant();
        SeaSourceChange[] changes = CaptureSourceChanges();
        try
        {
            return base.SaveChanges(acceptAllChangesOnSuccess) - changes.Length;
        }
        catch
        {
            DetachSourceChanges(changes);
            throw;
        }
    }

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        this.EnforceMultiTenant();
        SeaSourceChange[] changes = CaptureSourceChanges();
        try
        {
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken) - changes.Length;
        }
        catch
        {
            DetachSourceChanges(changes);
            throw;
        }
    }

    private SeaSourceChange[] CaptureSourceChanges()
    {
        SeaSourceChange[] changes = ChangeTracker.Entries()
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(entry => entry.Entity switch
            {
                Project project => CreateChange(SeaSourceKind.Project, project, entry.State),
                ProjectUser membership => CreateChange(SeaSourceKind.Project, membership.ProjectId, removed: false),
                Procedure procedure => CreateChange(SeaSourceKind.Procedure, procedure, entry.State),
                Event clinicalEvent => CreateChange(SeaSourceKind.Event, clinicalEvent, entry.State),
                Attachment attachment => CreateChange(SeaSourceKind.Attachment, attachment, entry.State),
                AttachmentIntegrityRecord integrity => CreateChange(
                    SeaSourceKind.AttachmentIntegrity, integrity.AttachmentId, removed: false),
                _ => null
            })
            .OfType<SeaSourceChange>()
            .ToArray();

        SourceChanges.AddRange(changes);
        return changes;
    }

    private SeaSourceChange CreateChange(SeaSourceKind kind, Entity source, EntityState state) =>
        CreateChange(kind, source.Id, state == EntityState.Deleted || source.DeletedAt.HasValue);

    private SeaSourceChange CreateChange(SeaSourceKind kind, Guid sourceId, bool removed) => new()
    {
        TenantId = CurrentTenantId,
        SourceKind = kind,
        SourceId = sourceId,
        Removed = removed
    };

    private void DetachSourceChanges(SeaSourceChange[] changes)
    {
        foreach (SeaSourceChange change in changes)
        {
            Entry(change).State = EntityState.Detached;
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        _ = modelBuilder.ConfigureUtcDateTimeColumns();
        _ = modelBuilder.HasDefaultSchema(nameof(Sea));

        _ = modelBuilder.ConfigureMultiTenant();

        _ = modelBuilder.Entity<SeaSourceChange>(entity =>
        {
            _ = entity.HasKey(change => change.Sequence);
            _ = entity.Property(change => change.Sequence).ValueGeneratedOnAdd();
            _ = entity.HasIndex(change => new { change.TenantId, change.Sequence });
            _ = entity.HasQueryFilter(change => change.TenantId == CurrentTenantId);
        });

        ConfigureTenantEntity<Project>(modelBuilder);
        ConfigureTenantEntity<ProjectObject>(modelBuilder);
        ConfigureTenantEntity<Procedure>(modelBuilder);
        ConfigureTenantEntity<Event>(modelBuilder);
        ConfigureAvailableAttachment(modelBuilder);
        ConfigureTenantEntity<Role>(modelBuilder);
        ConfigureTenantEntity<UserRole>(modelBuilder);
        ConfigureTenantEntity<EventRole>(modelBuilder);
        ConfigureTenantEntity<Receipt>(modelBuilder);
        ConfigureTenantEntity<ProjectUser>(modelBuilder);

        _ = modelBuilder.Entity<ProjectUser>(entity =>
        {
            _ = entity.HasIndex(pu => new { pu.ProjectId, pu.UserId });
        });

        _ = modelBuilder.Entity<ProjectStats>(eb =>
        {
            _ = eb.ToView("vw_ProjectStats");
            _ = eb.HasNoKey();
        });


        _ = modelBuilder.Entity<ProjectAttachmentView>(eb =>
        {
            _ = eb.ToView("vw_ProjectAttachments");
            _ = eb.HasNoKey();
            _ = eb.IsMultiTenant();
        });

        _ = modelBuilder.Entity<Project>(entity =>
        {
            _ = entity.Property(e => e.Metadata)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => DeserializeMetadata(v))
                .HasColumnType("jsonb")
                .HasDefaultValueSql("'{}'::jsonb");
            _ = entity.Ignore(p => p.Stats);
            _ = entity.Ignore(p => p.UserIds);

            _ = entity.Property(e => e.IdentificationCode)
                .HasMaxLength(256);

            _ = entity.HasIndex("TenantId", nameof(Project.IdentificationCode))
                .IsUnique()
                .HasFilter("\"IdentificationCode\" IS NOT NULL AND \"IdentificationCode\" <> ''");
        });

        _ = modelBuilder.Entity<ProjectObject>(entity =>
        {
            _ = entity.Property(e => e.ConcurrencyToken).IsConcurrencyToken();
            _ = entity.Property(e => e.Data)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => DeserializeMetadata(v))
                .HasColumnType("jsonb")
                .HasDefaultValueSql("'{}'::jsonb");

            _ = entity.Property(e => e.OwnerEntityType).HasMaxLength(128).IsRequired();
            _ = entity.Property(e => e.ObjectType).HasMaxLength(256).IsRequired();
            _ = entity.HasIndex("TenantId", nameof(ProjectObject.OwnerEntityType), nameof(ProjectObject.OwnerEntityId), nameof(ProjectObject.ObjectType));
            _ = entity.HasIndex("TenantId", nameof(ProjectObject.ObjectType), nameof(ProjectObject.OwnerEntityId));
        });

        _ = modelBuilder.Entity<ProcedureStats>(eb =>
        {
            _ = eb.ToView("vw_ProcedureStats");
            _ = eb.HasNoKey();
        });

        _ = modelBuilder.Entity<Procedure>(entity =>
        {
            _ = entity.Property(e => e.Metadata)
                .HasConversion(
                    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                    v => DeserializeMetadata(v))
                .HasDefaultValueSql("'{}'");

            _ = entity.Ignore(p => p.Stats);
        });

        _ = modelBuilder.Entity<EventStats>(eb =>
        {
            _ = eb.ToView("vw_EventStats");
            _ = eb.HasNoKey();
        });

        _ = modelBuilder.Entity<Event>()
            .Ignore(e => e.Stats);

        _ = modelBuilder.Entity<Attachment>()
            .Property(a => a.FileName)
            .HasMaxLength(Attachment.MaximumFileNameLength);

        EntityTypeBuilder<AttachmentIntegrityRecord> attachmentIntegrityRecord = modelBuilder.Entity<AttachmentIntegrityRecord>();
        _ = attachmentIntegrityRecord.HasIndex(entity => entity.AttachmentId).IsUnique();
        _ = attachmentIntegrityRecord.HasOne<Attachment>()
            .WithOne()
            .HasForeignKey<AttachmentIntegrityRecord>(entity => entity.AttachmentId)
            .OnDelete(DeleteBehavior.ClientNoAction);
        _ = attachmentIntegrityRecord.HasQueryFilter(entity => entity.TenantId == CurrentTenantId);
    }

    private static Dictionary<string, object?> DeserializeMetadata(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, object?>>(value, (JsonSerializerOptions?)null) ?? [];

    private static void ConfigureTenantEntity<TEntity>(ModelBuilder modelBuilder)
        where TEntity : Entity
    {
        EntityTypeBuilder<TEntity> entityBuilder = modelBuilder.Entity<TEntity>();

        _ = entityBuilder.HasQueryFilter(e =>
            EF.Property<DateTime?>(e, "DeletedAt") == null);

        _ = entityBuilder.IsMultiTenant();
    }

    private void ConfigureAvailableAttachment(ModelBuilder modelBuilder)
    {
        EntityTypeBuilder<Attachment> attachment = modelBuilder.Entity<Attachment>();
        _ = attachment.HasQueryFilter(entity =>
            entity.DeletedAt == null &&
            EF.Property<string>(entity, TenantIdPropertyName) == CurrentTenantId &&
            AttachmentIntegrityRecords.Any(record =>
                record.AttachmentId == entity.Id &&
                record.State == AttachmentIntegrityState.Verified));
        _ = attachment.IsMultiTenant();
    }
}
