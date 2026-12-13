import { QueryClient, QueryObserver } from "@tanstack/react-query";
import { expect, it, vi } from "vitest";
import { ClinicAssistantActionStatus } from "../api/generated/clinic/model/clinicAssistantActionStatus";
import { refreshActionEffects, refreshConfirmedAction } from "../features/clinic-assistant/actionEffects";
import { surgeryActionLabelKeys } from "../features/clinic-assistant/surgeryActionTypes";
import { surgeryKeys } from "../hooks/surgeries/surgeryKeys";

it("refreshes the open calendar only on a matching completed surgery action", async () => {
  const client = new QueryClient();
  const key = surgeryKeys.calendar("2026-01-01", "2026-02-01");
  const read = vi.fn(async () => 1);
  const close = new QueryObserver(client, {
    queryKey: key, queryFn: read, initialData: 0, staleTime: Infinity,
  }).subscribe(() => {});
  const actionId = "review";
  const actionType = Object.keys(surgeryActionLabelKeys)[0];
  const receipt = { actionId, status: ClinicAssistantActionStatus.Completed, completionPayload: null, failure: null };
  const detail = [actionId];
  client.setQueryData(detail, { actionId, actionType });
  await refreshConfirmedAction(client, detail, { ...receipt, status: ClinicAssistantActionStatus.Failed });
  await refreshConfirmedAction(client, detail, { ...receipt, status: ClinicAssistantActionStatus.Rejected });
  await refreshConfirmedAction(client, detail, { ...receipt, actionId: "another" });
  expect(read).not.toHaveBeenCalled();
  await refreshConfirmedAction(client, detail, receipt);
  expect(client.getQueryData(key)).toBe(1);
  await refreshActionEffects(client, actionType);
  expect(read).toHaveBeenCalledTimes(2);
  close();
  client.clear();
});
