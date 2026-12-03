using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Contracts.Responses;

namespace Vitarish.Clinic.Api;

internal static class ClinicResearchCitationEndpoint
{
    public static async Task<IResult> ListAsync(
        [FromServices] ReadPublishedResearchReport read,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.GetTypedHeaders().CacheControl = new CacheControlHeaderValue { NoStore = true };
        var options = await read.ListAsync(cancellationToken);
        return Results.Ok(options.Select(option => new ClinicResearchReportOptionResponse(
            option.Definition.DefinitionId, option.Definition.Version, option.Title,
            option.Period.Start, option.Period.EndExclusive)).ToArray());
    }

    public static async Task<IResult> ReadAsync(
        Guid citationId,
        [FromServices] ReadPublishedResearchReport read,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.GetTypedHeaders().CacheControl = new CacheControlHeaderValue { NoStore = true };
        var report = await read.ExecuteAsync(citationId, cancellationToken);
        return report is null ? Results.NotFound() : Results.Ok(new ClinicResearchCitationResponse(
            report.CitationId,
            report.Definition.DefinitionId,
            report.Definition.Version,
            report.Period.Start,
            report.Period.EndExclusive,
            report.SourceCutoff,
            report.Measures.Select(measure => new ClinicResearchMeasureResponse(measure.Key, measure.Percentage)).ToArray()));
    }
}
