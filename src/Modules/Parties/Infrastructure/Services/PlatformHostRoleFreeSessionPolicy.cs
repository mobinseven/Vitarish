using MediatR;
using Microsoft.Extensions.Options;
using Vitarish.Authentication.Application.Abstractions;
using Vitarish.Parties.Application.Onboarding;
using Vitarish.Parties.Application.SignIn;
using Vitarish.Parties.Application;
using Vitarish.Parties.Application.Abstractions;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Parties.Infrastructure.Services;

/// <summary>
/// Admits role-free sessions on registered onboarding, sign-in, patient portal, and clinic
/// front-page hosts. Clinic workspaces keep their own admission and resource policies.
/// </summary>
public sealed class PlatformHostRoleFreeSessionPolicy(ISender sender, IAppTenantDirectory? tenants = null, IRequestContext? request = null,
    IOptions<BrowserApplicationHostOptions>? applications = null, IClientInterfaceHostAccessor? hosts = null) : IRoleFreeSessionPolicy
{
    public async Task<bool> AllowsRoleFreeSessionAsync(CancellationToken cancellationToken = default) =>
        await sender.Send(new IsOnboardingHostQuery(), cancellationToken)
        || await sender.Send(new IsSignInHostQuery(), cancellationToken)
        || await sender.Send(new IsClinicFrontPageHostQuery(), cancellationToken)
        || (!string.IsNullOrWhiteSpace(request?.TenantId) && applications?.Value.PatientsUrl is { } patients &&
            Uri.TryCreate("https://" + hosts?.ClientInterfaceHost, UriKind.Absolute, out Uri? current) &&
            new Uri(patients).Host == current.Host)
        || (Guid.TryParse(request?.TenantId, out Guid tenantId) && tenants is not null &&
            await tenants.IsLiveAppTenantAsync(tenantId, BrowserApplicationTenants.PatientsAppId, cancellationToken));
}
