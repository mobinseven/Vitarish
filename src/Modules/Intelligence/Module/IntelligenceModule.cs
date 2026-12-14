using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Vitarish.Intelligence.Application.Abstractions;
using Vitarish.Intelligence.Application.Agents;
using Vitarish.Intelligence.Application.LiveTranscription;
using Vitarish.Intelligence.Domain.Options;
using Vitarish.Intelligence.Api;
using Vitarish.Intelligence.Infrastructure.DependencyInjection;
using Vitarish.Intelligence.Infrastructure.Services.Dispatching;
using Vitarish.Intelligence.Infrastructure.Services.OpenAi;
using Vitarish.Intelligence.Infrastructure.Services.Agents;
using Vitarish.Intelligence.Infrastructure.Data;
using Vitarish.Entities.Server.Extensions;
using Vitarish.Modules.Base.Core;

namespace Vitarish.Intelligence.Module;

/// <summary>
/// Module wiring for the Intelligence stack using the shared module contracts.
/// </summary>
public class IntelligenceModule : Modules.Base.Core.Module, IIntelligenceModule
{
    /// <inheritdoc />
    public override string Name => "Intelligence";

    public override async Task Initialize(WebApplication app)
    {
        _ = await app.MigrateDatabaseAsync<IntelligenceDbContext>();
    }

    public override void MapEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder endpoints) => endpoints.MapIntelligenceApi();

    public override void RegisterOptions(IServiceCollection services, IConfiguration configuration, string sectionPath)
    {
        bool evaluatedProfile = configuration.GetValue<bool>(Vitarish.Modules.Base.Core.Module.EvaluatedConfigurationEnabledKey);
        _ = services.AddOptions<AiOptions>()
            .BindConfiguration(sectionPath)
            .ValidateDataAnnotations()
            .Validate(options => !evaluatedProfile || string.IsNullOrWhiteSpace(options.DeepSeek.ApiKey) ||
                Uri.TryCreate(options.DeepSeek.BaseUrl, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps,
                $"{sectionPath}:DeepSeek:BaseUrl must be an absolute HTTPS URI when DeepSeek is enabled in the evaluated profile.")
            .ValidateOnStart();
        _ = services.AddOptions<AgentRuntimeOptions>()
            .BindConfiguration($"{sectionPath}:AgentRuntime")
            .Validate(options => options.HasValidVoiceConfiguration(),
                "Voice requires a trusted runtime and a valid clinic access scope.")
            .ValidateOnStart();
        _ = services.AddOptions<AgentConversationRetentionOptions>()
            .BindConfiguration($"{sectionPath}:AgentConversationRetention")
            .Validate(options => options.RetentionDays > 0 && options.CleanupIntervalHours > 0,
                "Agent conversation retention settings must be positive.")
            .ValidateOnStart();

        _ = services.AddOptions<LiveTranscriptionSettings>()
            .BindConfiguration($"{sectionPath}:LiveTranscription")
            .Validate(static settings =>
            {
                try
                {
                    settings.Validate();
                    return true;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }, "Live transcription limits, languages, and MIME types must form a valid bounded configuration.")
            .ValidateOnStart();
    }

    /// <inheritdoc />
    public override async Task Register(WebApplicationBuilder builder,
        Action<DbContextOptionsBuilder>? configureDbContext)
    {
        RegisterOptions(builder.Services, builder.Configuration, OptionsSectionPath);
        _ = builder.Services.AddTransientMultiTenantDbContext<IntelligenceDbContext>((_, options) => configureDbContext?.Invoke(options));
        _ = builder.Services.AddTransient<EfAgentConversationStore>();
        _ = builder.Services.AddTransient<IAgentConversationStore>(sp => sp.GetRequiredService<EfAgentConversationStore>());
        _ = builder.Services.AddMediatR(configuration =>
            configuration.RegisterServicesFromAssembly(typeof(RunAgentConversationHandler).Assembly));
        _ = builder.Services.AddSingleton<IIntelligenceModule, IntelligenceModule>();
        _ = builder.Services.AddSingleton<ModelRegistry>();
        _ = builder.Services.AddTransient<IResponder, ProviderDispatchingResponder>();
        _ = builder.Services.AddTransient<Vitarish.Intelligence.Application.Memory.IUserMemoryStore, Vitarish.Intelligence.Infrastructure.Services.Memory.ProfileUserMemoryStore>();
        _ = builder.Services.AddSingleton<IAgentToolDispatcher, RegisteredAgentToolDispatcher>();
        _ = builder.Services.AddSingleton<Vitarish.Intelligence.Application.PreparedActions.IPreparedActionStore, Vitarish.Intelligence.Infrastructure.Services.PreparedActions.RedisPreparedActionStore>();
        _ = builder.Services.AddTransient<Vitarish.Intelligence.Application.PreparedActions.PreparedActionLifecycle>();
        _ = builder.Services.AddScoped<IAgentConversationEndpointRegistry, AgentConversationEndpointRegistry>();
        _ = builder.Services.AddScoped<IAgentRuntimeToolEndpointRegistry, AgentRuntimeToolEndpointRegistry>();
        _ = builder.Services.AddScoped<Lazy<IAgentRuntimeToolEndpointRegistry>>(sp =>
            new(() => sp.GetRequiredService<IAgentRuntimeToolEndpointRegistry>()));
        _ = builder.Services.AddSingleton<IUniversalIntelligenceAgentTool, CalendarDateConversionTool>();
        _ = builder.Services.AddSingleton<Vitarish.Intelligence.Application.GuidedSurfaces.IPresentableResultStore, Vitarish.Intelligence.Infrastructure.Services.GuidedSurfaces.RedisPresentableResultStore>();
        _ = builder.Services.AddSingleton<Vitarish.Intelligence.Application.GuidedSurfaces.AgentToolPresentationCatalog>();
        _ = builder.Services.AddSingleton<Vitarish.Intelligence.Application.GuidedSurfaces.PresentableResultPublisher>();
        _ = builder.Services.AddSingleton<Vitarish.Intelligence.Application.GuidedSurfaces.PresentSurfaceTool>();
        _ = builder.Services.AddSingleton<Vitarish.Intelligence.Application.GuidedSurfaces.PresentedSurfaceCollector>();
        _ = builder.Services.AddSingleton<IAgentRuntimeCredentialService, HmacAgentRuntimeCredentialService>();
        _ = builder.Services.AddSingleton<IAgentRuntimeReplayGuard, AgentRuntimeReplayGuard>();
        _ = builder.Services.AddHttpClient<IAgentRunner, AgentRuntimeHttpRunner>((serviceProvider, client) =>
        {
            AgentRuntimeOptions options = serviceProvider.GetRequiredService<IOptions<AgentRuntimeOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl, UriKind.Absolute);
            client.Timeout = TimeSpan.FromMinutes(3);
        });
        _ = builder.Services.AddSingleton<ITranscriber, ProviderDispatchingTranscriber>();
        _ = builder.Services.AddSingleton(sp =>
            sp.GetRequiredService<IOptions<LiveTranscriptionSettings>>().Value);
        builder.Services.TryAddSingleton(TimeProvider.System);
        _ = builder.Services.AddSingleton<ITranscriptionProvider, OpenAiLiveTranscriptionProvider>();
        _ = builder.Services.AddSingleton<LiveTranscriptionCapabilitiesQuery>();
        _ = builder.Services.AddSingleton<LiveTranscriptionSessionFactory>();
        _ = builder.Services.AddSingleton(new RealtimeTranscriptionOriginPolicy(
            builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? []));
        _ = builder.Services.AddAntiforgery();
        _ = builder.Services.AddIntelligenceBackgroundJobs();
    }

}
