import { refreshShifts } from "../../scheduleChanges";
import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { listShifts, getShift, createShift, updateShift, deleteShift, type ShiftDescriptorDto, type ShiftWriteDto } from "../../../api/appointments/appointmentsApi";
import { appointmentKeys } from "../appointmentKeys";

export function useOwnerShifts(descriptor: ShiftDescriptorDto = {}) {
  return useQuery({
    queryKey: [...appointmentKeys.shifts, descriptor],
    queryFn: () => listShifts(descriptor),
  });
}

export function useOwnerShiftDetail(shiftId: string) {
  return useQuery({
    queryKey: appointmentKeys.shiftDetail(shiftId),
    queryFn: () => getShift(shiftId),
    enabled: !!shiftId,
  });
}

export function useCreateShift() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (shift: ShiftWriteDto) => createShift(shift),
    onSuccess: result => result.succeeded ? refreshShifts(qc) : undefined,
  });
}

export function useUpdateShift() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (shift: ShiftWriteDto) => updateShift(shift),
    onSuccess: result => result.succeeded ? refreshShifts(qc) : undefined,
  });
}

export function useDeleteShift() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: deleteShift,
    onSuccess: result => result.succeeded ? refreshShifts(qc) : undefined,
  });
}
