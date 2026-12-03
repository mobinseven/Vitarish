using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Clinic.Infrastructure.Research;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Sea.Domain.Models;

namespace Vitarish.Clinic.Infrastructure.Data;

public class ClinicDbContext : DbContext, Finbuckle.MultiTenant.EntityFrameworkCore.IMultiTenantDbContext
{
    private readonly IRequestContext _requestContext;
    private readonly IHttpContextAccessor _httpContextAccessor;
    public TenantMismatchMode TenantMismatchMode => throw new NotImplementedException();
    public TenantNotSetMode TenantNotSetMode => throw new NotImplementedException();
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
    internal DbSet<ResearchBackfillCheckpointRow> ResearchBackfillCheckpoints => Set<ResearchBackfillCheckpointRow>();
    internal DbSet<ResearchBackfillSourceRow> ResearchBackfillSources => Set<ResearchBackfillSourceRow>();
    internal DbSet<ResearchPublicationRow> ResearchPublications => Set<ResearchPublicationRow>();
    internal DbSet<ResearchReviewCaseRow> ResearchReviewCases => Set<ResearchReviewCaseRow>();
    internal DbSet<ResearchReviewDecisionRow> ResearchReviewDecisions => Set<ResearchReviewDecisionRow>();
    internal DbSet<PatientView> PatientViews => Set<PatientView>();
    public DbSet<SurgeryView> SurgeryViews => Set<SurgeryView>();
    public DbSet<SurgerySuggestionView> SurgerySuggestionViews => Set<SurgerySuggestionView>();
    internal DbSet<ProjectStats> ProjectStats => Set<ProjectStats>();
    public ClinicDbContext(
    DbContextOptions<ClinicDbContext> options,
    IRequestContext requestIdentity,
    IHttpContextAccessor httpContextAccessor) : base(options)
    {
        _requestContext = requestIdentity;
        _httpContextAccessor = httpContextAccessor;

        this.EnforceMultiTenantOnTracking();
    }
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        _ = modelBuilder.Entity<ResearchBackfillCheckpointRow>(entity =>
        {
            _ = entity.ToTable(nameof(ResearchBackfillCheckpoints), nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.GenerationId, row.Kind });
            _ = entity.Property(row => row.Version).IsConcurrencyToken();
        });

        _ = modelBuilder.Entity<ResearchBackfillSourceRow>(entity =>
        {
            _ = entity.ToTable(nameof(ResearchBackfillSources), nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.GenerationId, row.Kind, row.SourceId });
            _ = entity.HasOne<ResearchBackfillCheckpointRow>().WithMany()
                .HasForeignKey(row => new { row.PracticeId, row.GenerationId, row.Kind });
        });

        _ = modelBuilder.Entity<ResearchPublicationRow>(entity =>
        {
            _ = entity.ToTable(nameof(ResearchPublications), nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.RevisionId })
                .HasName(ResearchPublicationLedger.RevisionKey);
            _ = entity.HasIndex(row => new { row.PracticeId, row.Sequence }).IsUnique()
                .HasDatabaseName(ResearchPublicationLedger.SequenceIndex);
            _ = entity.HasMany(row => row.Contributions).WithOne()
                .HasForeignKey(row => new { row.PracticeId, row.RevisionId });
            _ = entity.HasMany(row => row.Measures).WithOne()
                .HasForeignKey(row => new { row.PracticeId, row.RevisionId });
        });

        _ = modelBuilder.Entity<ResearchPublicationContributionRow>(entity =>
        {
            _ = entity.ToTable("ResearchPublicationContributions", nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.RevisionId, row.UnitId });
        });

        _ = modelBuilder.Entity<ResearchPublicationMeasureRow>(entity =>
        {
            _ = entity.ToTable("ResearchPublicationMeasures", nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.RevisionId, row.Position });
        });

        _ = modelBuilder.Entity<ResearchReviewCaseRow>(entity =>
        {
            _ = entity.ToTable(nameof(ResearchReviewCases), nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.CaseId });
            _ = entity.HasIndex(row => new
            {
                row.PracticeId, row.PatientId, row.DefinitionId, row.DefinitionVersion,
                row.PeriodStart, row.PeriodEndExclusive, row.HighestSequence, row.CommittedCount
            }).IsUnique().HasDatabaseName(ResearchReviewQueue.EvidenceRevisionIndex);
            _ = entity.Property(row => row.Version).IsConcurrencyToken();
        });

        _ = modelBuilder.Entity<ResearchReviewDecisionRow>(entity =>
        {
            _ = entity.ToTable(nameof(ResearchReviewDecisions), nameof(Clinic));
            _ = entity.HasKey(row => new { row.PracticeId, row.CaseId, row.CommandId })
                .HasName(ResearchReviewQueue.CommandKey);
            _ = entity.HasOne<ResearchReviewCaseRow>().WithMany()
                .HasForeignKey(row => new { row.PracticeId, row.CaseId });
        });

        _ = modelBuilder.Entity<PatientView>(eb =>
        {
            _ = eb.ToView("mv_Patients", nameof(Clinic));
            _ = eb.HasNoKey();
            _ = eb.Property(patient => patient.TenantId).HasMaxLength(64);
            _ = eb.Property(patient => patient.UserIds).HasColumnType("text[]");
            _ = eb.Property(patient => patient.Tags).HasColumnType("text[]");
        });

        _ = modelBuilder.Entity<SurgeryView>(eb =>
        {
            _ = eb.ToView("mv_PatientSurgeries", nameof(Clinic));
            _ = eb.HasNoKey();
            _ = eb.Property(surgery => surgery.Data).HasColumnType("jsonb");
            _ = eb.Property(surgery => surgery.Team).HasColumnType("jsonb");
            if (Database.ProviderName == "Microsoft.EntityFrameworkCore.InMemory")
            {
                _ = eb.Property(surgery => surgery.Data).HasConversion(
                    value => value.RootElement.GetRawText(),
                    value => JsonDocument.Parse(value));
                _ = eb.Property(surgery => surgery.Team).HasConversion(
                    value => value.RootElement.GetRawText(),
                    value => JsonDocument.Parse(value));
            }
        });

        _ = modelBuilder.Entity<SurgerySuggestionView>(eb =>
        {
            _ = eb.ToView("mv_SurgerySuggestions", nameof(Clinic));
            _ = eb.HasNoKey();
        });

        _ = modelBuilder.Entity<ProjectStats>(eb =>
        {
            _ = eb.ToView("vw_ProjectStats", nameof(Sea));
            _ = eb.HasNoKey();
        });
    }

}
