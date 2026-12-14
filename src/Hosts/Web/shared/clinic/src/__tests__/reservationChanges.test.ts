import { focusManager, QueryClient, QueryObserver } from "@tanstack/react-query";
import { expect, it, vi } from "vitest";
import { getClinicGetTodayAppointmentCountQueryKey, getClinicListDashboardAppointmentsQueryKey } from "../api/generated/clinic/clinic";
import { appointmentKeys } from "../hooks/appointments/appointmentKeys";
import { surgeryKeys } from "../hooks/surgeries/surgeryKeys";
import { observeScheduleRecovery, refreshPatients, refreshReservations } from "../hooks/scheduleChanges";

it("updates every visible visit range and available capacity, leaving unrelated data fresh", async () => {
  const client = new QueryClient();
  const dateFrom = "2026-01-01";
  const dateTo = "2026-01-02";
  const keys = [
    getClinicGetTodayAppointmentCountQueryKey(),
    getClinicListDashboardAppointmentsQueryKey({ dateFrom, dateTo }),
    getClinicListDashboardAppointmentsQueryKey({ dateFrom, dateTo: dateFrom }),
    appointmentKeys.bookableDates("shift", dateFrom, dateTo),
    [...appointmentKeys.reservations, { dateFrom }],
  ];
  const read = vi.fn(async () => 2);
  const close = keys.map(queryKey => new QueryObserver(client, {
    queryKey, queryFn: read, initialData: 1, staleTime: Infinity,
  }).subscribe(() => {}));
  const inactive = appointmentKeys.reservationDetail("inactive");
  client.setQueryData(inactive, 1);
  client.setQueryData(appointmentKeys.services, 1);
  await refreshReservations(client);
  expect(read).toHaveBeenCalledTimes(keys.length);
  for (const key of keys) expect(client.getQueryData(key)).toBe(2);
  expect(client.getQueryState(inactive)?.isInvalidated).toBe(true);
  expect(client.getQueryState(appointmentKeys.services)?.isInvalidated).toBe(false);
  close.forEach(unsubscribe => unsubscribe());
  client.clear();
});

it("a patient rename invalidates both joined schedules without touching appointment totals", async () => {
  const client = new QueryClient();
  const day = "2026-01-02";
  const dashboard = getClinicListDashboardAppointmentsQueryKey({ dateFrom: day, dateTo: day });
  const calendar = surgeryKeys.calendar(day, day);
  const count = getClinicGetTodayAppointmentCountQueryKey();
  for (const key of [dashboard, calendar, count]) client.setQueryData(key, 1);
  await refreshPatients(client);
  expect(client.getQueryState(dashboard)?.isInvalidated).toBe(true);
  expect(client.getQueryState(calendar)?.isInvalidated).toBe(true);
  expect(client.getQueryState(count)?.isInvalidated).toBe(false);
  client.clear();
});

it("refreshes an open calendar in a background tab when another tab completes a reservation", async () => {
  const source = new QueryClient();
  const calendar = new QueryClient();
  const key = [...appointmentKeys.reservations, {}];
  const read = vi.fn(async () => ["booked"]);
  const unsubscribe = new QueryObserver(calendar, {
    queryKey: key, queryFn: read, initialData: [], staleTime: Infinity,
  }).subscribe(() => {});
  focusManager.setFocused(false);
  const stopSource = observeScheduleRecovery(source);
  const stopCalendar = observeScheduleRecovery(calendar);
  try {
    await refreshReservations(source);
    await vi.waitFor(() => expect(calendar.getQueryData(key)).toEqual(["booked"]));
    expect(read).toHaveBeenCalledTimes(1);
  } finally {
    stopSource();
    stopCalendar();
    focusManager.setFocused(undefined);
    unsubscribe();
    calendar.clear();
    source.clear();
  }
});
