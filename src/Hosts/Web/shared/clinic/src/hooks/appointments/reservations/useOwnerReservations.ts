import { refreshReservations } from "../../scheduleChanges";
import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { listReservations, getReservation, createReservation, updateReservationStatus, deleteReservation, type ReservationDescriptorDto } from "../../../api/appointments/appointmentsApi";
import { appointmentKeys } from "../appointmentKeys";

export function useOwnerReservations(descriptor: ReservationDescriptorDto = {}) {
  return useQuery({
    queryKey: [...appointmentKeys.reservations, descriptor],
    queryFn: ({ signal }) => listReservations(descriptor, signal),
  });
}

export function useOwnerReservationDetail(reservationId: string) {
  return useQuery({
    queryKey: appointmentKeys.reservationDetail(reservationId),
    queryFn: ({ signal }) => getReservation(reservationId, signal),
    enabled: !!reservationId,
  });
}

export function useCreateReservation() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: createReservation,
    onSuccess: result => result.succeeded ? refreshReservations(qc) : undefined,
  });
}

export function useUpdateReservationStatus() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, status }: { id: string; status: number }) => updateReservationStatus(id, status),
    onSuccess: result => result.succeeded ? refreshReservations(qc) : undefined,
    onError: (error) => {
      console.error("[useUpdateReservationStatus] failed", error);
    },
  });
}

export function useDeleteReservation() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: deleteReservation,
    onSuccess: result => result.succeeded ? refreshReservations(qc) : undefined,
  });
}
