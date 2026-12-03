using Microsoft.Extensions.DependencyInjection;
using Vitarish.Modules.Base.Core.BackgroundJobs;
using Vitarish.Requests.Application.Abstractions;

namespace Vitarish.Clinic.Infrastructure.Research;

/// <summary>Executes a narrowly scoped internal check without inheriting the browser principal.</summary>
internal static class ResearchPracticeExecution
{
    public static Task<T> RunAsync<T>(
        IServiceScopeFactory scopes, IRequestContext request, string authorizedPractice, string resource,
        Func<IServiceProvider, CancellationToken, Task<T>> check, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(authorizedPractice) || request.TenantId != authorizedPractice ||
            request.User?.Identity?.IsAuthenticated != true)
        {
            throw new UnauthorizedAccessException();
        }

        var scopeContext = new BackgroundRequestContext(
            TenantBackgroundExecutor.BackgroundAuthority, request.ClientId, request.OwnerId,
            authorizedPractice, resource, request.RequestId ?? Guid.NewGuid().ToString("N"));
        // A new DI scope alone still inherits the ambient HTTP principal.
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(async () =>
            {
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                services.GetRequiredService<IBackgroundRequestContextWriter>().SetContext(scopeContext);
                return await check(services, cancellationToken);
            }, cancellationToken);
        }
    }
}
