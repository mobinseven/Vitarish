using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using System.Text.Json;
using Vitarish.Entities.Server.Infrastructure.Search;
using Vitarish.Clinic.Domain.Models;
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

    private static readonly EntitySearchTextNormalizer SearchNormalizer = new();

    internal static string NormalizeSearchText(string text) => SearchNormalizer.Normalize(text);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // PostgreSQL translate deletes unmatched trailing source characters.
        var pairs = SearchNormalizer.Replacements.OrderBy(pair => pair.Replacement.Length == 0).ToArray();
        string variants = string.Concat(pairs.Select(pair => pair.Variant));
        string replacements = string.Concat(pairs.Select(pair => pair.Replacement));
        _ = modelBuilder.HasDbFunction(() => NormalizeSearchText(null!)).HasTranslation(arguments =>
        {
            SqlExpression text = arguments[0];
            SqlConstantExpression Literal(string value) => new(value, typeof(string), text.TypeMapping);
            SqlFunctionExpression normalized = new("pg_catalog", "normalize", [text, Literal("NFKC")],
                true, [true, true], typeof(string), text.TypeMapping);
            SqlFunctionExpression translated = new("translate", [normalized, Literal(variants), Literal(replacements)],
                true, [true, true, true], typeof(string), text.TypeMapping);
            return new SqlFunctionExpression("lower", [translated], true, [true], typeof(string), text.TypeMapping);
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
