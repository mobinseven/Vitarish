namespace Vitarish.Sea.Application.Search;

/// <summary>
/// The Search indexes Sea registers, and the metadata keys its documents carry. Sea owns these values; consumers
/// such as the Clinic assistant name the index and read the metadata through them. A hit is served only after Sea's
/// own Read check (Search module ADR-0001).
/// </summary>
public static class SeaSearchIndexes
{
    public const string Projects = "sea.projects";
    public const string Procedures = "sea.procedures";
    public const string Events = "sea.events";
    public const string Attachments = "sea.attachments";

    /// <summary>The project of an event, procedure or attachment document. A Clinic patient's project ID is the patient ID.</summary>
    public const string ProjectIdMetadata = "projectId";
    public const string ProcedureIdMetadata = "procedureId";
    public const string EventIdMetadata = "eventId";
}
