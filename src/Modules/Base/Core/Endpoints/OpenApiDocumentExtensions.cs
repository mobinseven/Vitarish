using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;

namespace Vitarish.Modules.Base.Core.Endpoints;

public static class OpenApiDocumentExtensions
{
    public static IServiceCollection AddModuleOpenApiDocument(this IServiceCollection services, string documentName, string moduleGroupName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(documentName);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleGroupName);

        return services.AddOpenApi(documentName, options =>
        {
            options.ShouldInclude = description => IsModuleOpenApiDescription(description, moduleGroupName);
            _ = options.AddOperationTransformer((operation, context, _) =>
            {
                ModuleEndpointOpenApiConvention? convention = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<ModuleEndpointOpenApiConvention>()
                    .LastOrDefault();
                if (convention?.Deprecated == true)
                {
                    operation.Deprecated = true;
                }
                QueryDependencies? dependencies = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<QueryDependencies>().SingleOrDefault();
                if (dependencies is not null)
                {
                    var resources = new JsonArray();
                    foreach (string resource in dependencies.Resources)
                        resources.Add(JsonValue.Create(resource));

                    operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                    operation.Extensions.Add(QueryDependencies.ExtensionName, new JsonNodeExtension(resources));
                }
                return Task.CompletedTask;
            });
        });
    }

    public static IServiceCollection AddModuleOpenApiDocuments(this IServiceCollection services, IEnumerable<string> moduleNames)
    {
        foreach (string name in moduleNames)
        {
            _ = services.AddModuleOpenApiDocument(name, name);
        }
        return services;
    }

    private static bool IsModuleOpenApiDescription(ApiDescription description, string moduleGroupName)
    {
        if (string.Equals(description.GroupName, moduleGroupName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return description.ActionDescriptor.EndpointMetadata
            .OfType<ITagsMetadata>()
            .SelectMany(metadata => metadata.Tags)
            .Any(tag => string.Equals(tag, moduleGroupName, StringComparison.OrdinalIgnoreCase));
    }
}
