using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Requests.Domain.Entities;

namespace Vitarish.Clinic.Infrastructure.Data;

public sealed class ClinicDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ClinicDbContext>
{
    public ClinicDbContext CreateDbContext(string[] args)
    {
        DbContextOptions<ClinicDbContext> options = new DbContextOptionsBuilder<ClinicDbContext>()
            .UseNpgsql("Host=localhost;Database=vitarish-clinic-design")
            .Options;
        return new ClinicDbContext(options, new DesignTimeRequestContext(), new HttpContextAccessor());
    }

    private sealed class DesignTimeRequestContext : IRequestContext
    {
        private const string DesignTime = "design-time";

        public string Authority => DesignTime;
        public string? ClientId => null;
        public string? OwnerId => null;
        public string? UserId => null;
        public string? TenantId => DesignTime;
        public string? ResourceId => null;
        public string? TraceId => null;
        public string? RequestId => DesignTime;
        public string? AdditionalInfo => null;
        public System.Security.Claims.ClaimsPrincipal? User => null;
        public Request GetRequest() => new() { Authority = Authority, TenantId = TenantId!, RequestId = RequestId! };
    }
}
