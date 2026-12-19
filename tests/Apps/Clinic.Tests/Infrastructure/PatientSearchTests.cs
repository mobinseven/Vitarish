using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Moq;
using Testcontainers.PostgreSql;
using Vitarish.Clinic.Domain.Models;
using Vitarish.Clinic.Infrastructure.Assistant.Operations;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Clinic.Infrastructure.Handlers;
using Vitarish.Entities.Server.Infrastructure.Search;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Testing;

namespace Vitarish.Clinic.Tests.Infrastructure;

public sealed class PatientSearchTests
{
    private const string Tenant = "practice";
    private const string OtherTenant = "other";
    private const string Owner = "owner";
    private const string Run = "run";
    private const string PatientName = "بیمار آزمایش جراحی";

    [DockerFact]
    public async Task List_count_and_assistant_match_the_same_patient_in_postgresql()
    {
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<ClinicDbContext>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var context = new SearchContext(options);
        await context.Database.EnsureCreatedAsync();
        Guid id = Guid.NewGuid();
        context.PatientViews.AddRange(
            new PatientView { Id = id, TenantId = Tenant, Name = PatientName, Description = "كيان نیم‌فاصله Ａda 50%_off" },
            new PatientView { Id = Guid.NewGuid(), TenantId = Tenant, Name = "50XXoff" },
            new PatientView { Id = Guid.NewGuid(), TenantId = OtherTenant, Name = PatientName });
        await context.SaveChangesAsync();

        PatientViewQueryShape shape = new(new EntitySearchPatternFactory(new EntitySearchTextNormalizer()));
        AssistantSearch assistant = new(context, shape, new EphemeralDataProtectionProvider(), new FakeTimeProvider());
        foreach (string search in new[] { PatientName, "آزمایش", "ازمایش", "جراحي", "کیان", "نیمفاصله", "ada", "50%_off" })
        {
            var query = shape.ApplyFilters(shape.CreateQuery(context, null), Tenant, search, false);
            (await query.CountAsync()).Should().Be(1);
            (await query.Take(1).Select(patient => patient.Id).SingleAsync()).Should().Be(id);
            (await query.Skip(1).AnyAsync()).Should().BeFalse();
            var result = await assistant.SearchAsync(Tenant, Owner, Run, search, null, default);
            var candidate = result.Candidates.Should().ContainSingle().Which;
            candidate.DisplayName.Should().Be(PatientName);
            var resolved = await assistant.ResolveAsync(Tenant, Owner, Run, candidate.CandidateToken, default);
            resolved!.PatientId.Should().Be(id);
            (await assistant.ResolveAsync(OtherTenant, Owner, Run, candidate.CandidateToken, default)).Should().BeNull();
        }
    }

    // Seed existing rows without requiring the upstream project tables used to build the view.
    private sealed class SearchContext(DbContextOptions<ClinicDbContext> options)
        : ClinicDbContext(options, Mock.Of<IRequestContext>(request => request.TenantId == Tenant), new HttpContextAccessor())
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            var patients = modelBuilder.Entity<PatientView>();
            _ = patients.ToTable(patients.Metadata.GetViewName()!, patients.Metadata.GetViewSchema());
            _ = patients.HasKey(patient => patient.Id);
        }
    }
}
