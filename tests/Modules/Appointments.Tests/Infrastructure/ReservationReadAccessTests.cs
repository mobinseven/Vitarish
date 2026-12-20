using System.Net.Mime;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Testcontainers.PostgreSql;
using Vitarish.Appointments.Api;
using Vitarish.Appointments.Application;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Contracts.Requests;
using Vitarish.Appointments.Contracts.Routes;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Entities;
using Vitarish.Appointments.Domain.Mappers;
using Vitarish.Appointments.Infrastructure.Data;
using Vitarish.Appointments.Infrastructure.Repositories;
using Vitarish.Appointments.Infrastructure.Services;
using Vitarish.Testing;
using Vitarish.Audit.Application;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Modules.Base.Core.Endpoints;
using Vitarish.Requests.Application;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Appointments.Tests.Infrastructure;

public sealed class ReservationReadAccessTests
{
    private const string Tenant = "practice";
    private const string Actor = "member";
    private const string Other = "another";

    [DockerFact]
    public async Task Staff_filter_reaches_postgres_before_paging_and_preserves_own_records()
    {
        await using PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await postgres.StartAsync();
        var request = Context(Tenant, Actor, IdentityDefinitions.TenantUser);
        await using AppointmentsDbContext db = new(new DbContextOptionsBuilder<AppointmentsDbContext>()
            .UseNpgsql(postgres.GetConnectionString()).Options, [], request);
        await db.Database.MigrateAsync();
        Shift shift = new() { Id = Guid.NewGuid(), StartTime = new(9, 0), EndTime = new(12, 0) };
        db.Shifts.Add(shift);
        Guid mine = Guid.NewGuid();
        db.Reservations.AddRange(
            new Reservation { Id = Guid.NewGuid(), ShiftId = shift.Id, ReservingPartyId = Other },
            new Reservation { Id = Guid.NewGuid(), ShiftId = shift.Id, ReservingPartyId = null },
            new Reservation { Id = mine, ShiftId = shift.Id, ReservingPartyId = Actor });
        await db.SaveChangesAsync();

        ReservationRepository repository = new(db, request);
        ReservationReadScope staff = new(Tenant, Actor, false);
        ReservationDescriptorDto filter = new() { ReservingPartyId = Other, Take = 1 };
        var scoped = staff.Restrict(filter)!.ToDescriptor();
        var visible = Assert.Single(await repository.GetAsync(scoped, default));
        Assert.Equal(mine, visible.Id);
        Assert.True(staff.Includes(visible.ToRead()));
        Assert.Equal(Other, filter.ReservingPartyId);
        Assert.Equal(1, await repository.CountAsync(staff.Restrict(new())!.ToDescriptor(), default));
        Assert.Equal(3, await repository.CountAsync(new ReservationReadScope(Tenant, Actor, true)
            .Restrict(new())!.ToDescriptor(), default));
    }

    [Theory]
    [InlineData(Tenant, null)]
    [InlineData(Tenant, " ")]
    [InlineData(null, Actor)]
    public async Task Missing_identity_never_becomes_an_unfiltered_read(string? tenant, string? subject)
    {
        var manager = Manager(Context(tenant, subject, IdentityDefinitions.PlatformAdmin), Mock.Of<IReservationManager>(MockBehavior.Strict));
        Assert.Empty((await manager.GetListAsync(new(), default)).Value!);
        Assert.Empty((await manager.GetPartedAsync(new(), default)).Value!.Items);
        Assert.Equal(0, (await manager.CountAsync(new(), default)).Value);
        Assert.Equal(EntityErrorCode.NotFound, Assert.Single((await manager.GetAsync(Guid.NewGuid(), default)).Errors).Code);
    }

    [Fact]
    public async Task Staff_can_read_their_own_detail_but_a_different_practices_owner_role_does_not_elevate_them()
    {
        var request = Context(Tenant, Actor, Context(Other, Actor, IdentityDefinitions.TenantOwner).GetTenantOwnerRole());
        var own = new ReservationReadDto { Id = Guid.NewGuid(), ReservingPartyId = Actor };
        var unrelated = new ReservationReadDto { Id = Guid.NewGuid(), ReservingPartyId = Other };
        Mock<IReservationManager> raw = new(MockBehavior.Strict);
        raw.Setup(m => m.GetAsync(own.Id, default)).ReturnsAsync(EntityResult<ReservationReadDto>.Success(own));
        raw.Setup(m => m.GetAsync(unrelated.Id, default)).ReturnsAsync(EntityResult<ReservationReadDto>.Success(unrelated));
        var manager = Manager(request, raw.Object);
        Assert.Equal(own.Id, (await manager.GetAsync(own.Id, default)).Value!.Id);
        Assert.Equal(EntityErrorCode.NotFound, Assert.Single((await manager.GetAsync(unrelated.Id, default)).Errors).Code);
    }

    [Theory]
    [InlineData(IdentityDefinitions.TenantUser, false)]
    [InlineData(IdentityDefinitions.TenantOwner, true)]
    [InlineData(IdentityDefinitions.PlatformAdmin, true)]
    public async Task Refresh_endpoints_enforce_the_dashboard_scope_even_with_a_foreign_filter(string role, bool elevated)
    {
        var request = Context(Tenant, Actor, role);
        Mock<IReservationManager> raw = new(MockBehavior.Strict);
        Guid id = Guid.NewGuid();
        ReservationReadDto foreign = new() { Id = id, ReservingPartyId = Other };
        raw.Setup(m => m.GetAsync(id, It.IsAny<CancellationToken>())).ReturnsAsync(EntityResult<ReservationReadDto>.Success(foreign));
        raw.Setup(m => m.GetListAsync(It.IsAny<ReservationDescriptorDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ReservationDescriptorDto descriptor, CancellationToken _) =>
                EntityResult<IReadOnlyList<ReservationReadDto>>.Success(descriptor.ReservingPartyId == Other ? [foreign] : []));

        var builder = WebApplication.CreateBuilder();
        var services = builder.Services;
        services.AddSingleton(request);
        services.AddSingleton(Mock.Of<ISecurityAuditWriter>());
        services.AddSingleton(raw.Object);
        services.AddSingleton<IAccessControlledReservationManager>(Manager(request, raw.Object));
        services.AddSingleton(Mock.Of<IShiftManager>());
        services.AddSingleton(Mock.Of<IShiftBookableDateQueryService>());
        services.AddSingleton(Mock.Of<IShiftBookingPolicyManager>());
        services.AddSingleton(Mock.Of<IShiftReminderPolicyManager>());
        services.AddSingleton(Mock.Of<ITemporaryHoldManager>());
        services.AddSingleton(Mock.Of<IServiceManager>());
        services.AddSingleton(Mock.Of<IServiceTypeManager>());
        services.AddSingleton(Mock.Of<IServiceProviderManager>());
        await using var app = builder.Build();
        app.MapAppointmentsApi();
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).ToArray();

        DefaultHttpContext Read(string operation)
        {
            var endpoint = endpoints.Single(e => e.Metadata.GetMetadata<ModuleEndpointOpenApiConvention>()?.OperationId == operation);
            Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(), item => item.Policy == IdentityDefinitions.TenantAccess);
            Assert.NotNull(endpoint.Metadata.GetMetadata<QueryDependencies>());
            DefaultHttpContext http = new() { RequestServices = app.Services, User = request.User! };
            http.SetEndpoint(endpoint);
            http.Response.Body = new MemoryStream();
            return http;
        }

        var list = Read(AppointmentsApiOperations.ListReservations);
        list.Request.Method = HttpMethods.Post;
        list.Request.Headers[RequestIdentityConstants.RequestIdHeader] = Guid.NewGuid().ToString();
        list.Request.ContentType = MediaTypeNames.Application.Json;
        list.Request.Body = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(
            new ListReservationsRequest(new() { ReservingPartyId = Other })));
        list.Request.ContentLength = list.Request.Body.Length;
        list.Features.Set(Mock.Of<IHttpRequestBodyDetectionFeature>(feature => feature.CanHaveBody));
        await list.GetEndpoint()!.RequestDelegate!(list);
        Assert.Equal(StatusCodes.Status200OK, list.Response.StatusCode);
        list.Response.Body.Position = 0;
        using var payload = await JsonDocument.ParseAsync(list.Response.Body);
        Assert.Equal(elevated ? 1 : 0, payload.RootElement.GetArrayLength());
        raw.Verify(m => m.GetListAsync(It.Is<ReservationDescriptorDto>(d =>
            d.ReservingPartyId == (elevated ? Other : Actor)), It.IsAny<CancellationToken>()), Times.Once);

        var detail = Read(AppointmentsApiOperations.GetReservation);
        detail.Request.Method = HttpMethods.Get;
        detail.Request.RouteValues[nameof(id)] = id.ToString();
        await detail.GetEndpoint()!.RequestDelegate!(detail);
        Assert.Equal(elevated ? StatusCodes.Status200OK : StatusCodes.Status404NotFound, detail.Response.StatusCode);
    }

    private static AccessControlledReservationManager Manager(IRequestContext context, IReservationManager raw) =>
        new(context, raw, Mock.Of<IShiftBookingPolicyEngine>(), Mock.Of<IStatusCoordinator>());

    private static IRequestContext Context(string? tenant, string? actor, string role)
    {
        Mock<IRequestContext> context = new();
        context.SetupGet(c => c.UserId).Returns(actor);
        context.SetupGet(c => c.TenantId).Returns(tenant);
        string claim = role switch
        {
            IdentityDefinitions.TenantOwner => context.Object.GetTenantOwnerRole(),
            IdentityDefinitions.TenantUser => context.Object.GetTenantUserRole(),
            _ => role
        };
        ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim(ClaimTypes.Role, claim)], "test"));
        context.SetupGet(c => c.User).Returns(principal);
        return context.Object;
    }
}
