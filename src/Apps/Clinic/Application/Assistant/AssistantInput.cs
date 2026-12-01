namespace Vitarish.Clinic.Application.Assistant;

public sealed record AssistantInput(string Message, Guid? SelectedAppointmentId = null);
