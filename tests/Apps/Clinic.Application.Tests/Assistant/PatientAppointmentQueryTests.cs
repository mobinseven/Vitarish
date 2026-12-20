using FluentAssertions;
using Moq;
using Vitarish.Appointments.Application.Abstractions;
using Vitarish.Appointments.Domain.Dto;
using Vitarish.Appointments.Domain.Enums;
using Vitarish.Appointments.Domain.Models;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Appointments;
using Vitarish.Entities.Contracts.Models;
using Vitarish.Intelligence.Application.Agents;
using Xunit;

namespace Vitarish.Clinic.Application.Tests.Assistant;

public sealed class PatientAppointmentQueryTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Next_appointment_uses_the_effective_occurrence_and_excludes_holds_and_waitlists(bool practiceScope)
    {
        Guid patient = Guid.NewGuid();
        Guid shift = Guid.NewGuid();
        Guid booking = Guid.NewGuid();
        DateOnly date = new(2030, 1, 2);
        const string execution = "run";
        const string practice = "practice-1";
        const string owner = "owner-1";
        const string token = "candidate";
        Mock<IAssistantPatientSearch> candidates = new(MockBehavior.Strict);
        candidates.Setup(item => item.ResolveAsync(practice, owner, execution, token, default))
            .ReturnsAsync(new AssistantCandidateReference(patient, practice, owner, execution, "Sara Example", "", ""));
        AgentExecutionContext context = new(execution, new Dictionary<string, string>
        {
            [AssistantRunMetadata.PracticeId] = practice,
            [AssistantRunMetadata.AuthenticatedUserId] = owner,
            [AssistantRunMetadata.CurrentUtc] = "2030-01-02T10:00:00Z",
            [AssistantRunMetadata.SubjectKind] = practiceScope ? AssistantSubjects.PracticeKind : AssistantSubjects.PatientKind,
            [AssistantRunMetadata.PatientId] = (practiceScope ? Guid.Empty : patient).ToString("D")
        });
        Mock<IReservationManager> reservations = new(MockBehavior.Strict);
        reservations.Setup(item => item.GetListAsync(It.Is<ReservationDescriptorDto>(query =>
                query.ReservingPartyId == patient.ToString("D") && query.IsHold == false), default))
            .ReturnsAsync(EntityResult<IReadOnlyList<ReservationReadDto>>.Success([
                new() { Id = booking, Date = date, ShiftId = shift, Status = ReservationStatus.Confirmed },
                new() { Id = Guid.NewGuid(), Date = date, ShiftId = Guid.NewGuid(), Status = ReservationStatus.Pending, IsHold = true },
                new() { Id = Guid.NewGuid(), Date = date, ShiftId = Guid.NewGuid(), Status = ReservationStatus.Waitlisted }
            ]));
        Mock<IShiftManager> shifts = new(MockBehavior.Strict);
        shifts.Setup(item => item.GetAsync(shift, default)).ReturnsAsync(EntityResult<ShiftReadDto>.Success(new ShiftReadDto
        {
            Id = shift, TimeZone = "UTC", StartTime = new(9, 0), EndTime = new(10, 0)
        }));
        Mock<IShiftBookableDateQueryService> occurrences = new(MockBehavior.Strict);
        occurrences.Setup(item => item.GetScheduledDatesAsync(shift,
                It.Is<ShiftDateRangeQuery>(range => range.DateFrom == date && range.DateTo == date), default))
            .ReturnsAsync([new() { ShiftId = shift, Date = date, OriginalDate = date.AddDays(-1), StartTime = new(11, 0), EndTime = new(12, 0) }]);
        PatientAppointmentQueryService queries = new(reservations.Object, shifts.Object, occurrences.Object, candidates.Object);

        PatientAppointmentQueryResult result = await queries.QueryAsync(context, true, 1, practiceScope ? token : null, default);

        PatientAppointmentSummary next = result.Appointments.Should().ContainSingle().Which;
        next.ReservationId.Should().Be(booking);
        next.StartTime.Should().Be(new TimeOnly(11, 0));
        next.EndTime.Should().Be(new TimeOnly(12, 0));
        result.HasMore.Should().BeFalse();
    }
}
