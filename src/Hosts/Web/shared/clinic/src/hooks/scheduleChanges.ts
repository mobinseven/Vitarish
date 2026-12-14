import type { QueryClient } from "@tanstack/react-query";
import { bindQueryChanges } from "@vitarish/api-client";
import { clinicQueryDependencies, resources } from "../api/generated/clinic/queryDependencies";
import { appointmentKeys } from "./appointments/appointmentKeys";
import { patientKeys } from "./patients/patientKeys";
import { surgeryKeys } from "./surgeries/surgeryKeys";

type Resource = typeof resources[keyof typeof resources];
const reservationChannels = new WeakMap<QueryClient, BroadcastChannel>();
const reservationChannelName = `vitarish.clinic.${resources.Reservations}`;

function scheduleDependencies() {
  const generated = clinicQueryDependencies();
  return [
    ...Object.values(generated),
    { prefix: surgeryKeys.calendars, reads: generated.ClinicListSurgeryCalendar.reads },
    { prefix: appointmentKeys.reservations, reads: [resources.Reservations] },
    { prefix: appointmentKeys.availability(), reads: [resources.Reservations, resources.Shifts] },
  ];
}

export function observeScheduleRecovery(client: QueryClient) {
  const stopRecovery = bindQueryChanges<Resource>(client, scheduleDependencies()).recover();
  if (typeof BroadcastChannel === "undefined") return stopRecovery;

  // The clinic's browser origin scopes this hint. The receiving tab still reads through its authenticated API.
  const channel = new BroadcastChannel(reservationChannelName);
  reservationChannels.set(client, channel);
  channel.onmessage = ({ data }) => {
    if (data === resources.Reservations) void refresh(client, resources.Reservations);
  };
  return () => {
    stopRecovery();
    channel.close();
    if (reservationChannels.get(client) === channel) reservationChannels.delete(client);
  };
}

/** Include detail and edit views after successful writes, without periodically refetching forms. */
function refresh(client: QueryClient, resource: Resource) {
  return bindQueryChanges<Resource>(client, [
    ...scheduleDependencies(),
    { prefix: surgeryKeys.all, reads: [resources.Surgeries] },
    { prefix: appointmentKeys.shifts, reads: [resources.Shifts] },
    { prefix: appointmentKeys.services, reads: [resources.Services] },
    { prefix: patientKeys.all, reads: [resources.Patients] },
  ]).refresh([resource]);
}

export function refreshReservations(client: QueryClient) {
  reservationChannels.get(client)?.postMessage(resources.Reservations);
  return refresh(client, resources.Reservations);
}
export const refreshSurgeries = (client: QueryClient) => refresh(client, resources.Surgeries);
export const refreshShifts = (client: QueryClient) => refresh(client, resources.Shifts);
export const refreshServices = (client: QueryClient) => refresh(client, resources.Services);
export const refreshPatients = (client: QueryClient) => refresh(client, resources.Patients);
