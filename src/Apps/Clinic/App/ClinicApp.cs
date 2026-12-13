using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Vitarish.Apps.Base.Core;
using Microsoft.AspNetCore.Builder;
using Vitarish.Clinic.Api;
using Vitarish.Clinic.Application;
using Vitarish.Clinic.Contracts;
using Vitarish.Clinic.Api.Assistant;
using Vitarish.Clinic.Api.Authorization;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Clinic.Infrastructure.Extensions;
using Vitarish.Clinic.Agents;
using Vitarish.Entities.Server.Extensions;
using Vitarish.Modules.Base.Core;
using Vitarish.Intelligence.Domain.Options;
using Vitarish.Parties.Application.Onboarding;
using Vitarish.Parties.Application.Apps;

namespace Vitarish.Clinic.App;

public class ClinicApp : Vitarish.Apps.Base.Core.App
{
    public override string Name => "Clinic";

    public override Task Register(WebApplicationBuilder builder, Action<DbContextOptionsBuilder>? configureDbContext = null)
    {
        _ = builder.Services.AddTransientMultiTenantDbContext<ClinicDbContext>((_, options) => configureDbContext?.Invoke(options));
        _ = builder.Services.AddClinicInfrastructure();
        _ = builder.Services.AddClinicApiAuthorization();
        // People create their own clinics through self-service tenant onboarding.
        SelfServiceTenantProfile selfService = new(ClinicTenant.AppId, ClinicSpecialties.All);
        _ = builder.Services.AddSingleton(selfService);
        _ = builder.Services.AddSingleton(new PlatformApp(ClinicTenant.AppId, ClinicTenant.Name, PlatformAppAvailability.Live, true, selfService));
        _ = builder.Services.AddSingleton(new AssistantOptions(
            builder.Configuration[AgentRuntimeOptions.ModelConfigurationKey]
            ?? builder.Configuration[AiOptions.DefaultResponseModelConfigurationKey]
            ?? throw new InvalidOperationException($"{AiOptions.DefaultResponseModelConfigurationKey} must be configured.")));
        _ = builder.Services.AddAssistantComposition();
        _ = builder.Services.AddTransient<AssistantConversationEndpoint>();
        _ = builder.Services.AddTransient<Vitarish.Intelligence.Application.Agents.IVoiceConversation, AssistantConversationEndpoint>();
        _ = builder.Services.AddTransient<Vitarish.Intelligence.Application.Agents.IAgentConversationEndpoint>(sp => sp.GetRequiredService<AssistantConversationEndpoint>());
        _ = builder.Services.AddTransient<ClinicRuntimeToolEndpoint>();
        _ = builder.Services.AddTransient<Vitarish.Intelligence.Application.Agents.IAgentRuntimeToolEndpoint>(sp => sp.GetRequiredService<ClinicRuntimeToolEndpoint>());

        return Task.CompletedTask;
    }

    public override Task Initialize(WebApplication app)
    {
        return app.InitializeViews();
    }

    public override void MapEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints) => endpoints.MapClinicApi();
}
