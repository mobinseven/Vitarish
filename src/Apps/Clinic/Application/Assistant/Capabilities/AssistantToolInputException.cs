namespace Vitarish.Clinic.Application.Assistant.Capabilities;

/// <summary>Expected invalid tool input. The message is model-facing and must contain only source-owned guidance.</summary>
public sealed class AssistantToolInputException(string safeMessage) : Exception(safeMessage);
