import { expect, test } from "@playwright/test";
import { Routes } from "../../apps/private-practice-owner/src/app/routes";
import { enMessages } from "../../apps/private-practice-owner/src/localization/messages/en";
import { faMessages } from "../../apps/private-practice-owner/src/localization/messages/fa";
import { clinicMessageCatalogs } from "../../shared/clinic/src/localization/catalogs";
import { formatDate } from "../../shared/clinic/src/localization";
import { formatAppointmentTimeOfDay } from "../../shared/clinic/src/features/clinic-assistant/appointmentPresentation";
import { intelligenceMessageCatalogs } from "../../shared/intelligence/src/localization/catalogs";
import { mockFixtureIds } from "../../shared/mock-runtime/src/mockStore";
import { describeSurgeryFlow } from "./surgerySteps";

// Walks the owner's full-page assistant against the mock API: the starters, a reply with a prepared review group,
// a patient chosen from search results continuing in the same timeline, returning to the clinic, and a new conversation.
const pageCompileTimeoutMilliseconds = 60_000;

describeSurgeryFlow("clinic-assistant-flow", [async ({ page, locale, capture }) => {
  const clinic = clinicMessageCatalogs[locale].clinic;
  const workspace = clinic.assistantWorkspace;
  const owner = locale === "fa" ? faMessages : enMessages;
  const group = intelligenceMessageCatalogs[locale].intelligence.guidedSurface.actionGroup;
  const transcript = page.getByRole("log", { name: clinic.operationsAssistant.messages.label });
  const operationsDraft = page.getByRole("textbox", { name: clinic.operationsAssistant.composer.label });
  const patientDraft = page.getByRole("textbox", { name: clinic.clinicAssistant.composer.label });
  const activeContext = page.getByRole("group", { name: workspace.context });

  const expectRightAligned = async () => {
    const userRow = transcript.locator('[data-slot="chat-message-user"]').last();
    const bubble = userRow.locator('[data-slot="chat-message-bubble"]');
    const rowBounds = await userRow.boundingBox();
    const bubbleBounds = await bubble.boundingBox();
    expect(rowBounds).toBeTruthy();
    expect(bubbleBounds).toBeTruthy();
    expect(bubbleBounds!.x + bubbleBounds!.width).toBeCloseTo(rowBounds!.x + rowBounds!.width, 0);
  };

  await test.step("starters", async () => {
    await page.goto(Routes.Clinic.Assistant, { waitUntil: "load" });
    await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
    await page.addStyleTag({ content: "nextjs-portal { display: none !important; }" });
    await expect(page.getByRole("heading", { name: workspace.suggestions.title })).toBeVisible({ timeout: pageCompileTimeoutMilliseconds });
    const retiredCountLabel = locale === "fa" ? "تعداد نوبت‌های امروز" : "Today's appointment count";
    await expect(page.getByRole("button", { name: retiredCountLabel, exact: true })).toHaveCount(0);
    await capture("assistant-starters");
  });

  await test.step("commands from navigation and shortcut", async () => {
    const menu = page.getByRole("button", { name: owner.appShell.menu.open, exact: true });
    const closeMenu = page.getByRole("button", { name: owner.appShell.menu.close, exact: true });
    const trigger = page.getByRole("button", { name: owner.commandPalette.open, exact: true });
    const dialog = page.getByRole("dialog", { name: owner.commandPalette.open });
    const search = dialog.getByPlaceholder(owner.commandPalette.placeholder);
    const mobileMenu = await menu.isVisible();

    if (mobileMenu) await menu.click({ timeout: 10_000 });
    await trigger.focus();
    await page.keyboard.press("Enter");
    await expect(search).toBeFocused();
    await page.keyboard.press("ArrowDown");
    await expect(dialog).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(dialog).toBeHidden();
    await expect(trigger).toBeFocused();

    await closeMenu.click({ timeout: 10_000 });
    if (!mobileMenu) {
      await trigger.click({ timeout: 10_000 });
      await expect(search).toBeFocused();
      await page.keyboard.press("Escape");
      await expect(trigger).toBeFocused();
      await menu.click({ timeout: 10_000 });
    }

    await operationsDraft.focus();
    await page.keyboard.press("Control+k");
    await expect(search).toBeFocused();
    await page.keyboard.press("Escape");
    await expect(dialog).toBeHidden();
    await expect(operationsDraft).toBeFocused();
  });


  await test.step("prepared shifts", async () => {
    await page.getByRole("button", { name: new RegExp(workspace.suggestions.items.addShift.title) }).click();
    await expect(page.getByRole("button", { name: group.confirmAll })).toBeVisible({ timeout: pageCompileTimeoutMilliseconds });
    await expectRightAligned();
    await capture("assistant-prepared-group");
  });

  await test.step("presented appointments", async () => {
    await page.getByRole("textbox", { name: clinic.operationsAssistant.composer.label }).fill(locale === "fa" ? "نوبت‌های این هفته را نشان بده" : "Show me appointments this week");
    await page.getByRole("button", { name: clinic.operationsAssistant.composer.send }).click();
    await expect(page.getByRole("img", { name: new RegExp(intelligenceMessageCatalogs[locale].intelligence.surface.chartLabel.split("{")[0].trim()) })).toBeInViewport({ timeout: pageCompileTimeoutMilliseconds });
    await capture("assistant-presented-appointments");
  });

  await test.step("presented free slots", async () => {
    const question = locale === "fa" ? "کدام زمان‌های نوبت این هفته هنوز آزاد است؟" : "Which free slots are left this week?";
    const send = page.getByRole("button", { name: clinic.operationsAssistant.composer.send });
    await operationsDraft.fill(question);
    await send.click();
    // A list that is the whole surface renders its records, one card per slot.
    const [first, second] = mockFixtureIds.assistantOccurrenceDates.map((date) => formatDate(date, locale));
    const firstSlot = transcript.getByRole("button").filter({ hasText: first });
    const secondSlot = transcript.getByRole("button").filter({ hasText: second });
    await expect(firstSlot).toHaveAttribute("aria-pressed", "false", { timeout: pageCompileTimeoutMilliseconds });
    await expect(secondSlot).toHaveAttribute("aria-pressed", "false");
    // The earlier reply keeps its own chart under it.
    await expect(page.getByRole("img", { name: new RegExp(intelligenceMessageCatalogs[locale].intelligence.surface.chartLabel.split("{")[0].trim()) })).toHaveCount(1);
    await capture("assistant-presented-slots");
  });

  await test.step("patient search results", async () => {
    await page.getByRole("textbox", { name: clinic.operationsAssistant.composer.label }).fill(workspace.suggestions.items.findPatient.prompt);
    await page.getByRole("button", { name: clinic.operationsAssistant.composer.send }).click();
    // The newest turn is scrolled into view, below the earlier review cards.
    // The model presented the search as a surface, so its card replaces the plain candidate list.
    await expect(page.getByRole("heading", { name: locale === "fa" ? "بیماران پیدا‌شده" : "Matching patients" })).toBeInViewport({ timeout: pageCompileTimeoutMilliseconds });
    await expect(page.getByRole("region", { name: clinic.operationsAssistant.candidates.label })).toHaveCount(0);
    await capture("assistant-patient-candidates");
  });

  await test.step("patient focus", async () => {
    const surface = intelligenceMessageCatalogs[locale].intelligence.surface;
    await page.getByRole("log").getByRole("button", { name: new RegExp(`^${surface.openRecord.split("{")[0].trim()}`) }).first().click();
    await expect(activeContext).toBeInViewport({ timeout: pageCompileTimeoutMilliseconds });
    await expect(patientDraft).toBeInViewport();
    const composerBounds = await patientDraft.boundingBox();
    expect(composerBounds).toBeTruthy();
    expect(composerBounds!.y + composerBounds!.height).toBeGreaterThan((page.viewportSize()?.height ?? 0) * 0.85);
    await expectRightAligned();
    await capture("assistant-patient-focus");
  });

  await test.step("completed appointment action", async () => {
    const confirm = transcript.getByRole("button", { name: clinic.clinicAssistant.actions.confirmAppointment });
    await expect(confirm).toBeVisible();
    const deadlines = transcript.getByText(clinic.clinicAssistant.fields.expiration, { exact: true });
    const pendingDeadlines = await deadlines.count();
    expect(pendingDeadlines).toBeGreaterThan(0);
    await confirm.click();
    const receipt = transcript.getByRole("status").filter({ hasText: clinic.clinicAssistant.status.completed });
    await receipt.scrollIntoViewIfNeeded();
    await expect(receipt).toBeInViewport();
    const { contrast, usesSuccessForeground } = await receipt.getByText(clinic.clinicAssistant.status.completed, { exact: true }).evaluate((label) => {
      // Draw the CSS color layers to sRGB so translucent theme colors are included.
      const canvas = document.createElement("canvas");
      canvas.width = canvas.height = 1;
      const context = canvas.getContext("2d")!;
      const backgrounds: string[] = [];
      for (let element: Element | null = label; element; element = element.parentElement) {
        backgrounds.unshift(getComputedStyle(element).backgroundColor);
      }
      const paint = (color: string) => {
        context.fillStyle = color;
        context.fillRect(0, 0, 1, 1);
      };
      const luminance = () => {
        const [r, g, b] = Array.from(context.getImageData(0, 0, 1, 1).data).slice(0, 3).map((value) => {
          const channel = value / 255;
          return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
        });
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
      };
      backgrounds.forEach(paint);
      const background = luminance();
      const labelColor = getComputedStyle(label).color;
      paint(labelColor);
      const foreground = luminance();
      const probe = document.createElement("span");
      probe.style.color = "var(--success-soft-foreground)";
      label.append(probe);
      const usesSuccessForeground = labelColor === getComputedStyle(probe).color;
      probe.remove();
      return {
        contrast: (Math.max(foreground, background) + 0.05) / (Math.min(foreground, background) + 0.05),
        usesSuccessForeground,
      };
    });
    expect(contrast).toBeGreaterThanOrEqual(4.5);
    expect(usesSuccessForeground).toBe(true);
    await expect(deadlines).toHaveCount(pendingDeadlines - 1);
    await expect(transcript.getByText(mockFixtureIds.reservation, { exact: false })).toHaveCount(0);
    await capture("assistant-completed-appointment");
  });

  await test.step("back to the clinic", async () => {
    const clear = page.getByRole("button", { name: workspace.focus.clear });
    await clear.focus();
    await clear.press("Enter");
    await expect(operationsDraft).toBeFocused();
    const jump = page.getByRole("button", { name: workspace.latest });
    if (await jump.isVisible()) await jump.click();
    await expect(page.getByRole("separator", { name: workspace.backToClinic })).toBeInViewport();
    await expect(activeContext).toHaveCount(0);
    await expect(operationsDraft).toBeInViewport();
    await capture("assistant-back-to-clinic");
  });

  await test.step("read earlier with a growing draft", async () => {
    const jump = page.getByRole("button", { name: workspace.latest });
    await transcript.focus();
    await transcript.press("Home");
    await expect.poll(() => transcript.evaluate((element) => element.scrollTop)).toBe(0);
    await expect(jump).toBeEnabled();
    const scrollTop = await transcript.evaluate((element) => element.scrollTop);
    await operationsDraft.fill(Array.from({ length: 20 }, () => "نوبت Monday 09:30").join("\n"));
    await expect(operationsDraft).toBeInViewport();
    expect(await transcript.evaluate((element) => element.scrollTop)).toBeCloseTo(scrollTop, 0);
    expect(await transcript.evaluate((element) => {
      for (let ancestor = element.parentElement; ancestor; ancestor = ancestor.parentElement) {
        if (ancestor.scrollHeight > ancestor.clientHeight + 1 && /^(auto|scroll)$/.test(getComputedStyle(ancestor).overflowY)) return false;
      }
      return document.documentElement.scrollHeight <= window.innerHeight + 1;
    })).toBe(true);
    await jump.click();
    await expect.poll(() => transcript.evaluate((element) => element.scrollHeight - element.clientHeight - element.scrollTop)).toBeLessThanOrEqual(4);
    await capture("assistant-latest-growing-draft");
    const viewport = page.viewportSize();
    if (viewport && viewport.width < 600) {
      // Exercise the same available-height constraint as a resized mobile keyboard.
      await page.setViewportSize({ width: 320, height: Math.floor(viewport.height * 0.65) });
      await expect(operationsDraft).toBeInViewport({ ratio: 1 });
      await expect(page.getByRole("button", { name: clinic.operationsAssistant.composer.send })).toBeInViewport({ ratio: 1 });
      expect(await transcript.evaluate((element) => element.clientHeight > 0 && element.scrollHeight > element.clientHeight)).toBe(true);
      await capture("assistant-reduced-viewport");
      await page.setViewportSize(viewport);
    }
    await operationsDraft.clear();
  });

  await test.step("mixed-script message", async () => {
    const mixed = locale === "fa" ? "نوبت Monday 09:30 را بررسی کن" : "Check the Monday 09:30 نوبت";
    await operationsDraft.fill(mixed);
    await page.getByRole("button", { name: clinic.operationsAssistant.composer.send }).click();
    const message = transcript.getByText(mixed, { exact: true });
    await expect(message).toBeVisible();
    await message.scrollIntoViewIfNeeded();
    expect(await message.evaluate((element) => getComputedStyle(element).direction)).toBe(locale === "fa" ? "rtl" : "ltr");
    await expectRightAligned();
    await capture("assistant-mixed-script");
  });

  await test.step("new conversation", async () => {
    const start = page.getByRole("button", { name: workspace.newConversation, exact: true });
    const dialog = page.getByRole("dialog");
    await start.click();
    await expect(dialog.getByRole("heading", { name: workspace.newConversationTitle })).toBeVisible();
    await capture("assistant-new-conversation");
    await dialog.getByRole("button", { name: owner.common.actions.cancel, exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(start).toBeFocused();
    await expectRightAligned();

    await start.click();
    await dialog.getByRole("button", { name: workspace.newConversation, exact: true }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole("heading", { name: workspace.suggestions.title })).toBeVisible();
    await expect(start).toBeDisabled();
  });
  await test.step("choose, review, and confirm a dated shift occurrence", async () => {
    const question = locale === "fa" ? "کدام زمان‌های نوبت این هفته هنوز آزاد است؟" : "Which free slots are left this week?";
    const send = page.getByRole("button", { name: clinic.operationsAssistant.composer.send });
    await operationsDraft.fill(question);
    await send.click();
    // A list that is the whole surface renders its records, one card per slot.
    const [first, second] = mockFixtureIds.assistantOccurrenceDates.map((date) => formatDate(date, locale));
    const firstSlot = transcript.getByRole("button").filter({ hasText: first });
    const secondSlot = transcript.getByRole("button").filter({ hasText: second });
    await expect(firstSlot).toHaveAttribute("aria-pressed", "false", { timeout: pageCompileTimeoutMilliseconds });
    await expect(secondSlot).toHaveAttribute("aria-pressed", "false");
    await firstSlot.click();
    await expect(activeContext).toContainText(first);
    await page.getByRole("button", { name: workspace.occurrenceContext.change }).click();
    await expect(firstSlot).toBeFocused();
    await secondSlot.focus();
    await secondSlot.press("Enter");
    await expect(secondSlot).toHaveAttribute("aria-pressed", "true");
    await expect(firstSlot).toHaveAttribute("aria-pressed", "false");
    await expect(activeContext).toContainText(second);
    await capture("assistant-selected-shift-occurrence");

    const followUp = locale === "fa" ? "این نوبت شیفت را تا ۱۷ کوتاه کن" : "Shorten this shift occurrence to 17:00";
    await operationsDraft.fill(followUp);
    await send.click();
    const title = clinic.operationsAssistant.shiftReview.title;
    const review = transcript.getByRole("heading", { name: title, exact: true });
    await expect(review).toBeVisible({ timeout: pageCompileTimeoutMilliseconds });
    await expect(transcript.getByText(clinic.operationsAssistant.shiftReview.singleDate, { exact: true })).toBeVisible();
    await capture("assistant-dated-shift-review");
    const viewport = page.viewportSize();
    if (viewport && viewport.width < 600) {
      await page.setViewportSize({ width: 354, height: 225 });
      await operationsDraft.fill(Array.from({ length: 15 }, () => "نوبت Monday 09:30").join("\n"));
      await expect(operationsDraft).toBeInViewport();
      await expect(send).toBeInViewport();
      await expect.poll(() => transcript.evaluate((element) => {
        for (let parent = element.parentElement; parent; parent = parent.parentElement) {
          if (parent.scrollHeight > parent.clientHeight + 1 && /^(auto|scroll)$/.test(getComputedStyle(parent).overflowY)) return 0;
        }
        return element.clientHeight;
      })).toBeGreaterThan(16);
      await transcript.press("End");
      await expect(transcript.getByRole("button", { name: clinic.operationsAssistant.reject, exact: true }).last()).toBeInViewport({ ratio: 0.75 });
      await capture("assistant-short-height-with-dated-review");
      await operationsDraft.clear();
      await page.setViewportSize(viewport);
    }
    await transcript.getByRole("button", { name: clinic.operationsAssistant.confirm, exact: true }).last().click();
    await expect(transcript.getByRole("status").filter({ hasText: clinic.clinicAssistant.status.completed })).toBeVisible();
    await capture("assistant-dated-shift-receipt");

    await page.getByRole("button", { name: workspace.occurrenceContext.clear }).press("Enter");
    await expect(operationsDraft).toBeFocused();
    const earlierMessage = transcript.locator('[data-slot="chat-message-user"]').filter({ hasText: followUp });
    await expect(earlierMessage).toContainText(second);
    await operationsDraft.fill(question);
    await send.click();
    const endTime = (time: string) => formatAppointmentTimeOfDay(time, locale)!;
    await expect(firstSlot.last()).toContainText(endTime("18:00"));
    await expect(secondSlot.last()).toContainText(endTime("17:00"));
  });
}]);
