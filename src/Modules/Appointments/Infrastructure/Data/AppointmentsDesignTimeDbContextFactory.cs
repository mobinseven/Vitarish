using System.Security.Claims;
using Microsoft.EntityFrameworkCore.Design;
using Vitarish.Requests.Application.Abstractions;
using Vitarish.Requests.Domain.Entities;

namespace Vitarish.Appointments.Infrastructure.Data;

public sealed class AppointmentsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppointmentsDbContext>
{
    private const string DatabaseConnectionEnvironmentVariable = "VITARISH_DB_CONNECTION";

    public AppointmentsDbContext CreateDbContext(string[] args)
    {
        string connectionString = Environment.GetEnvironmentVariable(DatabaseConnectionEnvironmentVariable)
            ?? "Host=localhost;Database=vitarish-appointments-design";
        DbContextOptions<AppointmentsDbContext> options = new DbContextOptionsBuilder<AppointmentsDbContext>()
            .UseNpgsql(connectionString)
            .Options;
        return new AppointmentsDbContext(options, [], new DesignTimeRequestContext());
    }

    // Migration scaffolding constructs the tenant model without a runtime request.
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
        public ClaimsPrincipal? User => null;
        public Request GetRequest() => new() { Authority = DesignTime, TenantId = DesignTime, RequestId = DesignTime };
    }
}
