using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Vitarish.Clinic.Application.Research;
using Vitarish.Clinic.Contracts.Responses;

namespace Vitarish.Clinic.Api;

internal static class ClinicResearchReviewEndpoint
{
    public static async Task<IResult> ListAsync(
        Guid? after,
        [FromServices] ListResearchReviewCases list,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.GetTypedHeaders().CacheControl = new CacheControlHeaderValue { NoStore = true };
        var page = await list.ExecuteAsync(after, cancellationToken);
        return page is null ? Results.NotFound() : Results.Ok(new ClinicResearchReviewPageResponse(
            page.Cases.Select(item => new ClinicResearchReviewCaseResponse(item.CaseId, item.PatientId, item.Version,
                item.Definition.DefinitionId, item.Definition.Version, item.Period.Start, item.Period.EndExclusive,
                item.OutcomeCells.Order(StringComparer.Ordinal).ToArray())).ToArray(), page.NextAfter));
    }

    public static async Task<IResult> SearchEvidenceAsync(
        Guid caseId,
        ClinicSearchResearchReviewEvidenceRequest request,
        [FromServices] SearchResearchCaseEvidence search,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.GetTypedHeaders().CacheControl = new CacheControlHeaderValue { NoStore = true };
        if (caseId == Guid.Empty || string.IsNullOrWhiteSpace(request.Query) ||
            request.Query.Length > SearchResearchCaseEvidence.MaximumQueryLength)
        {
            return Results.BadRequest();
        }

        var locations = await search.ExecuteAsync(caseId, request.Query, cancellationToken);
        return locations is null ? Results.NotFound() : Results.Ok(locations.Select(location =>
            new ClinicResearchEvidenceLocationResponse(location.SourceKind.ToString(), location.SourceId, location.Passage))
            .ToArray());
    }

    public static async Task<IResult> AdjudicateAsync(
        Guid caseId,
        ClinicAdjudicateResearchCaseRequest request,
        [FromServices] AdjudicateResearchCase adjudicate,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        http.Response.GetTypedHeaders().CacheControl = new CacheControlHeaderValue { NoStore = true };
        if (caseId == Guid.Empty || request.CommandId == Guid.Empty || request.ExpectedVersion < 0 ||
            !Enum.TryParse<ResearchReviewChoice>(request.Choice, out var choice) || Enum.GetName(choice) != request.Choice ||
            !Enum.TryParse<ResearchReviewReason>(request.Reason, out var reason) || Enum.GetName(reason) != request.Reason)
        {
            return Results.BadRequest();
        }

        var decision = new ResearchReviewDecision(
            request.CommandId, caseId, request.ExpectedVersion, choice, reason, request.OutcomeCell);
        return await adjudicate.ExecuteAsync(decision, cancellationToken) switch
        {
            ResearchReviewOutcome.Recorded => Results.NoContent(),
            ResearchReviewOutcome.Conflict => Results.Conflict(),
            ResearchReviewOutcome.DecisionRequired => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.NotFound()
        };
    }
}
