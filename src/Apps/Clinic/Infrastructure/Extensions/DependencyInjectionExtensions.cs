using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Vitarish.Clinic.Application.Abstractions;
using Vitarish.Clinic.Application.Queries.Dashboard;
using Vitarish.Clinic.Application.Handlers;
using Vitarish.Clinic.Application.Assistant;
using Vitarish.Clinic.Application.Assistant.Presentation;
using Vitarish.Clinic.Application.Assistant.Capabilities;
using Vitarish.Clinic.Application.Assistant.Policies;
using Vitarish.Clinic.Infrastructure.Data;
using Vitarish.Clinic.Infrastructure.Handlers;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Appointments;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Prescriptions;
using Vitarish.Clinic.Application.Events;
using Vitarish.Clinic.Infrastructure.Events;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Events;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Patients;
using Vitarish.Clinic.Application.Assistant.Actions;
using Vitarish.Clinic.Infrastructure.Assistant.Actions;
using Vitarish.Clinic.Infrastructure.Assistant;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Operations;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Staff;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Procedures;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Communications;
using Vitarish.Clinic.Application.Assistant.Surgeries;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Surgery;
using Vitarish.Clinic.Infrastructure.Assistant.Operations;
using Vitarish.Clinic.Application.Assistant.Operations;
using Vitarish.Appointments.Application.AgentCapabilities;
using Vitarish.Clinic.Domain.Surgery;
using Vitarish.Sea.Application.Abstractions;
using Vitarish.Clinic.Infrastructure.Assistant.Capabilities.PracticeData;

namespace Vitarish.Clinic.Infrastructure.Extensions
{
    public static class DependencyInjectionExtensions
    {
        public static IServiceCollection AddClinicInfrastructure(this IServiceCollection services)
        {
            _ = services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(
                typeof(ClinicDbContext).Assembly,
                typeof(FindOrCreatePatientHandler).Assembly));
            _ = services.AddTransient<IPatientDirectory, SeaPatientDirectory>();
            _ = services.AddTransient<ISurgeryToolchain, SurgeryToolchain>();
            _ = services.AddTransient<ISurgeryCatalogStore, SeaSurgeryCatalogStore>();
            _ = services.AddTransient<ISurgerySettingsStore, SeaSurgerySettingsStore>();
            _ = services.AddTransient<ISurgeryPlanningAuthorization, TenantOwnerSurgeryPlanningAuthorization>();
            _ = services.AddTransient<ISurgeryTeamDirectory, UsersSurgeryTeamDirectory>();
            _ = services.AddTransient<AppointmentPresentation>();
            _ = services.AddTransient<IClinicDashboardQueries, ClinicDashboardQueries>();
            _ = services.AddTransient<IProjectObjectMaterializedViewRefresher, SurgeryMaterializedViewRefresher>();
            _ = services.AddSingleton(new ProjectObjectTypeDefinition(SurgeryObjectTypes.OwnerEntityType, SurgeryObjectTypes.ObjectType));
            _ = services.AddSingleton(new ProjectObjectTypeDefinition(SurgeryObjectTypes.CatalogOwnerEntityType, SurgeryObjectTypes.CatalogObjectType));
            _ = services.AddSingleton(new ProjectObjectTypeDefinition(SurgeryObjectTypes.CatalogOwnerEntityType, SurgeryObjectTypes.SettingsObjectType));
            _ = services.AddTransient<IClinicActorContext, RequestClinicActorContext>();
            _ = services.AddTransient<IAssistantContextFactory, HttpAssistantContextFactory>();
            _ = services.AddTransient<IAssistantVoiceContextFactory, HttpAssistantVoiceContextFactory>();
            _ = services.AddTransient<AppointmentActionReviewProjector>();
            _ = services.AddTransient<PrepareAssistantActions>();
            _ = services.AddTransient<IAssistantActionReviewProjector>(provider =>
                provider.GetRequiredService<AppointmentActionReviewProjector>());
            _ = services.AddTransient<IAssistantRoutePatientResolver, ClinicRoutePatientResolver>();
            _ = services.AddTransient<IAssistantPatientAccessVerifier, AssistantPatientAccessVerifier>();
            _ = services.AddTransient<IVisitsEventWriter, SeaVisitsEventWriter>();
            _ = services.AddTransient<IPrescriptionDraftWriter, MedicalPrescriptionDraftWriter>();
            _ = services.AddTransient<CreatePatientVisitsProcedureHandler>();
            _ = services.AddTransient<PatientViewQueryShape>();
            _ = services.AddTransient<PatientViewStatsLoader>();
            _ = services.AddTransient<PatientSurgeryDatesLoader>();
            _ = services.AddSingleton<AssistantAuthorizationPolicy>();
            _ = services.AddSingleton<AssistantToolAvailabilityPolicy>();
            _ = services.AddTransient<CheckAppointmentAvailabilityTool>();
            _ = services.AddTransient<PrepareAppointmentTool>();
            _ = services.AddTransient<ConfirmAppointmentTool>();
            _ = services.AddTransient<PatientAppointmentQueryService>();
            _ = services.AddTransient<GetNextPatientAppointmentTool>();
            _ = services.AddTransient<ListPatientAppointmentsTool>();
            _ = services.AddTransient<CountPatientAppointmentsTool>();
            _ = services.AddTransient<IAssistantCapability, AppointmentAgentCapability>();
            _ = services.AddTransient<IAssistantCapability, AppointmentReadAgentCapability>();
            _ = services.AddTransient<SearchPrescriptionTemplatesTool>();
            _ = services.AddTransient<GetPrescriptionTemplateRequirementsTool>();
            _ = services.AddTransient<ListPatientPrescriptionHistoryTool>();
            _ = services.AddTransient<GetPatientPrescriptionTool>();
            _ = services.AddTransient<GetPatientPrescriptionAttentionTool>();
            _ = services.AddTransient<PreparePrescriptionTool>();
            _ = services.AddTransient<ConfirmPrescriptionTool>();
            _ = services.AddTransient<IAssistantCapability, PrescriptionAgentCapability>();
            _ = services.AddTransient<IAssistantCapability, PrescriptionReadAgentCapability>();
            _ = services.AddTransient<ListPatientReminderStatusTool>();
            _ = services.AddTransient<IAssistantCapability, PatientReminderReadAgentCapability>();
            _ = services.AddSingleton<ISurgeryAssistantProposalStore, RedisSurgeryAssistantProposalStore>();
            _ = services.AddTransient<IAssistantCapability, PatientSurgeryAgentCapability>();
            _ = services.AddTransient<IAssistantCapability, SurgeryOperationsAgentCapability>();
            services.TryAddSingleton(TimeProvider.System);
            _ = services.AddTransient<IClinicalEventProcedureBoundary, SeaClinicalEventProcedureBoundary>();
            _ = services.AddSingleton<IClinicalEventProposalStore, RedisClinicalEventProposalStore>();
            _ = services.AddTransient<GetPatientProcedureContext>();
            _ = services.AddTransient<PrepareClinicalEvent>();
            _ = services.AddTransient<ConfirmClinicalEventProposal>();
            _ = services.AddTransient<GetPatientProcedureContextTool>();
            _ = services.AddTransient<PrepareClinicalEventTool>();
            _ = services.AddTransient<GetPatientFactualOverviewTool>();
            _ = services.AddTransient<GetPatientProfileTool>();
            _ = services.AddTransient<GetPatientRecordedClinicalFactsTool>();
            _ = services.AddTransient<IAssistantCapability, ClinicPatientReadAgentCapability>();
            _ = services.AddTransient<PatientProcedureRecords>();
            _ = services.AddTransient<IAssistantCapability, ProcedureReadCapability>();
            _ = services.AddTransient<IAssistantCapability, OperationsProcedureReadCapability>();
            _ = services.AddTransient<IAssistantCapability, ProcedureChangeCapability>();
            _ = services.AddTransient<IAssistantCapability, OperationsProcedureChangeCapability>();
            _ = services.AddTransient<IAssistantCapability, ClinicalEventAgentCapability>();
            _ = services.AddTransient<Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Setup.GetClinicSetupProgressTool>();
            _ = services.AddTransient<Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Setup.PrepareUpdateClinicProfileTool>();
            _ = services.AddTransient<IAssistantCapability, Vitarish.Clinic.Infrastructure.Assistant.Capabilities.Setup.SetupAssistantCapability>();
            _ = services.AddTransient<IAssistantPatientSearch, AssistantSearch>();
            _ = services.AddTransient<IPracticeDataAgentTool, PracticePrescriptionUsageTool>();
            _ = services.AddTransient<IPracticeDataAgentTool, PracticePrescribedPatientsTool>();
            _ = services.AddTransient<IPracticeDataAgentTool, PracticeNoteSearchTool>();
            _ = services.AddTransient<IAssistantCapability, PracticeDataAgentCapability>();
            _ = services.AddTransient<IAssistantOperationsAccessVerifier, UserAssistantOperationsAccessVerifier>();
            _ = services.AddTransient<IClinicOperationsAgentTool, SearchPatientsTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ListOperationsAppointmentsTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ListOperationsShiftsTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, CountOperationsAppointmentsTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, GetOperationsAppointmentTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, GetOperationsAvailabilityTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, GetOperationsShiftTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, GetOperationsOccurrencesTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ResolveOperationsServicesTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ResolveOperationsServiceTypesTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ResolveOperationsProvidersTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ConfirmOperationTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, PresentOperationTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, CompleteOperationTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ActivateShiftTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, PauseShiftTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, AppointmentAdministrationAgentTool>();
            _ = services.AddTransient<IClinicOperationsAgentTool, ReminderManagementAgentTool>();
            _ = services.AddTransient<SeaManagementClinicToolAdapter>();
            _ = services.AddTransient<AppointmentAdministrationAgentTool>();
            _ = services.AddTransient<ReminderManagementAgentTool>();
            _ = services.AddSingleton<IReminderSourceRegistry, ReminderSourceRegistry>();
            _ = services.AddSingleton<IReminderSourceDefinition, AppointmentReminderSourceDefinition>();
            _ = services.AddSingleton<IReminderSourceDefinition, SeaReminderSourceDefinition>();
            _ = services.AddTransient<IAssistantCapability, SeaManagementAgentCapability>();
            foreach (string toolName in new[] { ClinicAssistantActionToolNames.PrepareBookAppointment, ClinicAssistantActionToolNames.PrepareRescheduleAppointment, OperationsActionReview.PrepareCancelAppointmentToolName, ClinicAssistantActionToolNames.PrepareRejectAppointment, ClinicAssistantActionToolNames.PrepareCreateShift, ClinicAssistantActionToolNames.PrepareEditShift, ClinicAssistantActionToolNames.PrepareCloseShift, ClinicAssistantActionToolNames.PrepareCancelShift, ClinicAssistantActionToolNames.PrepareArchiveShift })
            {
                string capturedName = toolName;
                _ = services.AddTransient<IClinicOperationsAgentTool>(provider =>
                    new PrepareScheduleActionTool(
                        provider.GetRequiredService<IAppointmentSchedulingAgentCapability>(),
                        provider.GetRequiredService<IAssistantPatientSearch>(),
                        capturedName,
                        provider.GetRequiredService<AppointmentPresentation>()));
            }
            _ = services.AddTransient<IAssistantCapability, OperationsAgentCapability>();
            _ = services.AddTransient<PrepareInviteMemberTool>();
            _ = services.AddTransient<ListStaffMembersTool>();
            _ = services.AddTransient<PrepareRemoveMemberTool>();
            _ = services.AddTransient<IAssistantCapability, StaffAssistantCapability>();
            _ = services.AddTransient<AssistantCapabilityRegistry>();
            _ = services.AddTransient<AssistantToolDispatcher>();
            _ = services.AddTransient<IAssistantActionCommitter, AppointmentAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, PrescriptionAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, ClinicalEventAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, SurgeryAssistantActionCommitter>();
            _ = services.AddTransient<IClinicOperationsAgentTool, DatedShiftActionTool>();
            _ = services.AddTransient<IAssistantActionCommitter, DatedShiftActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, OperationsAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, SeaManagementAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, ProcedureChangeActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, AppointmentAdministrationAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, ReminderManagementAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, StaffInvitationAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, StaffRemovalAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitter, ClinicProfileAssistantActionCommitter>();
            _ = services.AddTransient<IAssistantActionCommitterRegistry, AssistantActionCommitterRegistry>();

            return services;
        }
    }
}
