import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { AgentTurnActivityStep as Step } from "@vitarish/intelligence";
import { afterEach, expect, it } from "vitest";
import { AssistantTurnActivity } from "../features/clinic-assistant/AssistantStates";
import { LocalizationProvider, clinicMessageCatalogs } from "../localization";

afterEach(cleanup);

it.each(["en", "fa"] as const)("keeps the expanded %s activity history in sync across model rounds", async (locale) => {
  const messages = clinicMessageCatalogs[locale];
  const activity = messages.clinic.operationsAssistant.activity;
  const panel = (steps: Step[]) => (
    <LocalizationProvider locale={locale} messages={messages}>
      <AssistantTurnActivity steps={steps} />
    </LocalizationProvider>
  );
  const steps = [Step.Started, Step.ModelRoundStarted, Step.ToolStarted];
  const { rerender } = render(panel(steps));
  expect(screen.getByText(activity.toolStarted, { selector: '[role="status"]' })).toBeVisible();
  fireEvent.click(screen.getByRole("button", { name: activity.title }));
  await screen.findByRole("list");
  rerender(panel([...steps, Step.ToolCompleted, Step.ModelRoundStarted]));

  const items = screen.getAllByRole("listitem");
  expect(items).toHaveLength(5);
  expect(items[1]).toHaveTextContent(activity.previous);
  expect(items[1]).toHaveTextContent(activity.preparing);
  expect(items[3]).toHaveTextContent(activity.toolCompleted);
  expect(items[4]).toHaveTextContent(activity.current);
  expect(items[4]).toHaveTextContent(activity.preparing);
});
