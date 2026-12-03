"use client";

import { Alert, Button, Tooltip } from "@heroui/react";
import { useQuery } from "@tanstack/react-query";
import { runAgentConversationTurn } from "@vitarish/intelligence";
import { AgentChatWorkspace, FaIcon } from "@vitarish/ui";
import { useEffect, useRef, useState, type ReactNode } from "react";
import { clinicGetResearchCitation, getClinicGetResearchCitationQueryKey } from "../../api/generated/clinic/clinic";
import type { ClinicResearchReportOptionResponse, RunClinicAssistantResponse } from "../../api/generated/clinic/model";
import { useLocalizedText } from "../../localization";
import { AssistantComposer } from "./AssistantPanel";

const researchAgentKey = "clinic.assistant.research";

export function ClinicResearchWorkspace({
  navigationControl,
  reports,
  onBack,
  review,
}: {
  navigationControl?: ReactNode;
  reports: readonly ClinicResearchReportOptionResponse[];
  onBack: () => void;
  review?: ReactNode;
}) {
  const { locale, t } = useLocalizedText();
  const request = useRef<AbortController | null>(null);
  const [pending, setPending] = useState(false);
  const [failed, setFailed] = useState(false);
  const [answer, setAnswer] = useState("");
  const [question, setQuestion] = useState("");
  const [citationId, setCitationId] = useState<string | null>(null);
  const [citations, setCitations] = useState<readonly string[]>([]);
  const citation = useQuery({
    queryKey: getClinicGetResearchCitationQueryKey(citationId ?? ""),
    queryFn: ({ signal }) => clinicGetResearchCitation(citationId!, undefined, signal),
    enabled: citationId !== null,
    retry: false,
    gcTime: 0,
  });
  useEffect(() => () => request.current?.abort(), []);

  async function ask(message: string) {
    if (request.current) return;
    const controller = new AbortController();
    request.current = controller;
    setCitationId(null);
    setCitations([]);
    setQuestion(message);
    setAnswer("");
    setFailed(false);
    setPending(true);
    try {
      const reply = await runAgentConversationTurn({
        agentKey: researchAgentKey,
        subjectKind: "practice",
        subjectId: "practice",
        message,
      }, { signal: controller.signal });
      if (!controller.signal.aborted) {
        const result = reply.result as RunClinicAssistantResponse | undefined;
        const text = result?.messages?.map(item => item.content).join("\n").trim();
        setAnswer(text ?? "");
        setCitations(result?.researchCitationIds ?? []);
        setFailed(!text);
      }
    } catch {
      if (!controller.signal.aborted) setFailed(true);
    } finally {
      request.current = null;
      if (!controller.signal.aborted) setPending(false);
    }
  }

  const number = new Intl.NumberFormat(locale, { style: "percent", maximumFractionDigits: 6 });

  return (
    <div dir={locale === "fa" ? "rtl" : "ltr"} className="flex min-h-0 flex-1 flex-col">
      <AgentChatWorkspace
        header={
          <header className="flex min-w-0 items-center gap-2">
            {navigationControl}
            <h1 className="min-w-0 flex-1 truncate text-lg font-semibold">{t("clinic.research.title")}</h1>
            <Tooltip>
              <Button variant="ghost" onPress={onBack} aria-label={t("clinic.research.back")}>
                <FaIcon icon="sparkles" aria-hidden="true" />
                <span className="hidden sm:inline">{t("clinic.research.back")}</span>
              </Button>
              <Tooltip.Content>{t("clinic.research.back")}</Tooltip.Content>
            </Tooltip>
          </header>
        }
        composer={reports.length > 0 ? <AssistantComposer scope="research" sessionKey={researchAgentKey} disabled={pending} onSubmit={ask} /> : null}
      >
        <div className="mx-auto grid w-full max-w-3xl gap-4 px-3 py-4">
          {review}
          {reports.length > 0 ? <section aria-label={t("clinic.research.availableReports")}>
            <h2 className="mb-2 text-sm font-semibold">{t("clinic.research.availableReports")}</h2>
            <ul className="flex flex-wrap gap-2">
              {reports.map(report => (
                <li key={`${report.definitionId}:${report.periodStart}`}>
                  <Tooltip>
                    <Button variant="secondary" isDisabled={pending} onPress={() => ask(
                      t("clinic.research.askForReport", {
                        title: report.title,
                        start: report.periodStart,
                        end: report.periodEndExclusive,
                      }),
                    )}>
                      <FaIcon icon="file-lines" aria-hidden="true" />
                      <span dir="auto">{report.title}</span>
                    </Button>
                    <Tooltip.Content>{report.title}</Tooltip.Content>
                  </Tooltip>
                </li>
              ))}
            </ul>
          </section> : null}
          {question ? <p className="font-medium" dir="auto">{question}</p> : null}
          <div role="status" className="whitespace-pre-wrap [overflow-wrap:anywhere]" dir="auto">
            {pending ? t("clinic.research.checking") : answer}
          </div>
          {failed ? <Alert status="danger"><Alert.Indicator /><Alert.Content><Alert.Title>{t("clinic.research.unavailable")}</Alert.Title></Alert.Content></Alert> : null}
          {citations.map(id => (
            <Tooltip key={id}>
              <Button variant="ghost" onPress={() => setCitationId(id)}>
                <FaIcon icon="link" aria-hidden="true" />
                {t("clinic.research.openCitation")}
              </Button>
              <Tooltip.Content>{t("clinic.research.openCitation")}</Tooltip.Content>
            </Tooltip>
          ))}
          {citationId ? (
            <section aria-label={t("clinic.research.openCitation")} aria-live="polite">
              {citation.isFetching ? t("clinic.research.checking") : citation.isError ? t("clinic.research.unavailable") : citation.data ? (
                <>
                  <h2 className="mb-2 text-sm font-semibold">
                    {reports.find(report => report.definitionId === citation.data.definitionId)?.title ?? t("clinic.research.openCitation")}
                  </h2>
                  <dl className="grid grid-cols-[minmax(0,1fr)_auto] gap-2">
                    {citation.data.measures.map(measure => (
                      <div key={measure.key} className="contents">
                        <dt dir="auto">{measure.key}</dt>
                        <dd>{number.format(Number(measure.percentage) / 100)}</dd>
                      </div>
                    ))}
                  </dl>
                </>
              ) : null}
            </section>
          ) : null}
        </div>
      </AgentChatWorkspace>
    </div>
  );
}
