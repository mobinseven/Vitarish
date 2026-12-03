"use client";

import { Alert, Button, Input, Label, ListBox, Select, Tooltip } from "@heroui/react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { FaIcon } from "@vitarish/ui";
import { useEffect, useRef, useState } from "react";
import { clinicAdjudicateResearchCase, clinicListResearchReviewCases, clinicSearchResearchReviewEvidence, getClinicListResearchReviewCasesQueryKey } from "../../api/generated/clinic/clinic";
import type { ClinicAdjudicateResearchCaseRequest, ClinicResearchEvidenceLocationResponse, ClinicResearchReviewCaseResponse, ClinicResearchReviewPageResponse } from "../../api/generated/clinic/model";
import { formatDate, useLocalizedText } from "../../localization";

const reviewChoices = ["Classify", "Exclude", "Defer"] as const;
const reviewReasons = [
  "ConflictingEvidence", "TimingUncertain", "EligibilityEstablished",
  "EligibilityNotEstablished", "OutcomeEstablished", "FurtherEvidenceRequired",
] as const;
const classify = reviewChoices[0];

export function researchReviewQuery(userId: string, after?: string) {
  const params = after ? { after } : undefined;
  return {
    queryKey: [...getClinicListResearchReviewCasesQueryKey(params), userId],
    queryFn: ({ signal }: { signal: AbortSignal }) => clinicListResearchReviewCases(params, undefined, signal),
    retry: false,
    gcTime: 0,
  };
}

export function ClinicResearchReviewQueue({
  firstPage,
  userId,
  onOpenPatient,
}: {
  firstPage: ClinicResearchReviewPageResponse;
  userId: string;
  onOpenPatient: (patientId: string) => void;
}) {
  const { t, locale } = useLocalizedText();
  const [after, setAfter] = useState<string>();
  const [selectedCase, setSelectedCase] = useState<string>();
  const query = useQuery({ ...researchReviewQuery(userId, after), enabled: after !== undefined });
  const page = after ? query.data : firstPage;
  const item = page?.cases.find(entry => entry.caseId === selectedCase);

  return (
    <section aria-label={t("clinic.research.review.title")} className="grid gap-3">
      <h2 className="text-sm font-semibold">{t("clinic.research.review.title")}</h2>
      {query.isError ? <p role="alert">{t("clinic.research.unavailable")}</p> : null}
      {page?.cases.length === 0 ? <p>{t("clinic.research.review.empty")}</p> : null}
      <ul className="grid gap-2">
        {page?.cases.map(entry => (
          <li key={entry.caseId}>
            <Tooltip>
              <Button variant="secondary" onPress={() => setSelectedCase(entry.caseId)}>
                <FaIcon icon="clipboard-list" aria-hidden="true" />
                {t("clinic.research.review.openCase", {
                  case: entry.caseId.slice(0, 8),
                  start: formatDate(entry.periodStart, locale),
                  end: formatDate(entry.periodEndExclusive, locale),
                })}
              </Button>
              <Tooltip.Content>{t("clinic.research.review.title")}</Tooltip.Content>
            </Tooltip>
          </li>
        ))}
      </ul>
      {item ? <ResearchReviewDecision key={`${item.caseId}:${item.version}`} item={item} onOpenPatient={onOpenPatient} /> : null}
      {page?.nextAfter ? (
        <Tooltip>
          <Button variant="ghost" onPress={() => { setSelectedCase(undefined); setAfter(page.nextAfter ?? undefined); }}>
            <FaIcon icon="list" aria-hidden="true" />
            {t("clinic.research.review.more")}
          </Button>
          <Tooltip.Content>{t("clinic.research.review.more")}</Tooltip.Content>
        </Tooltip>
      ) : null}
    </section>
  );
}

function ResearchReviewDecision({ item, onOpenPatient }: {
  item: ClinicResearchReviewCaseResponse;
  onOpenPatient: (patientId: string) => void;
}) {
  const { t } = useLocalizedText();
  const cache = useQueryClient();
  const [choice, setChoice] = useState<string>();
  const [reason, setReason] = useState<string>();
  const [cell, setCell] = useState<string>();
  const lastCommand = useRef<{ key: string; id: string } | null>(null);
  const mutation = useMutation({
    mutationFn: (command: ClinicAdjudicateResearchCaseRequest) => clinicAdjudicateResearchCase(item.caseId, command),
    onSuccess: () => cache.invalidateQueries({ queryKey: getClinicListResearchReviewCasesQueryKey() }),
  });

  function record() {
    if (!choice || !reason || (choice === classify && !cell) || mutation.isPending) return;
    const outcomeCell = choice === classify ? cell! : null;
    const key = JSON.stringify([choice, reason, outcomeCell]);
    if (lastCommand.current?.key !== key) lastCommand.current = { key, id: crypto.randomUUID() };
    mutation.mutate({
      commandId: lastCommand.current.id, expectedVersion: item.version, choice, reason, outcomeCell,
    });
  }

  return (
    <div className="grid min-w-0 gap-3 border-s border-border ps-3">
      <Tooltip>
        <Button variant="ghost" className="justify-self-start" onPress={() => onOpenPatient(item.patientId)}>
          <FaIcon icon="file-medical" aria-hidden="true" />
          {t("clinic.research.review.openRecord")}
        </Button>
        <Tooltip.Content>{t("clinic.research.review.openRecord")}</Tooltip.Content>
      </Tooltip>
      <ResearchEvidenceSearch caseId={item.caseId} />
      <div className="grid gap-3 sm:grid-cols-2">
        <ReviewSelect label={t("clinic.research.review.choice")} value={choice}
          options={reviewChoices.map(id => ({ id, label: t(`clinic.research.review.choices.${id}`) }))}
          onChange={setChoice} disabled={mutation.isPending} />
        <ReviewSelect label={t("clinic.research.review.reason")} value={reason}
          options={reviewReasons.map(id => ({ id, label: t(`clinic.research.review.reasons.${id}`) }))}
          onChange={setReason} disabled={mutation.isPending} />
        {choice === classify ? <ReviewSelect label={t("clinic.research.review.outcome")} value={cell}
          options={item.outcomeCells.map(id => ({ id, label: id }))} onChange={setCell} disabled={mutation.isPending} /> : null}
      </div>
      {mutation.isError ? (
        <Alert status="danger"><Alert.Indicator /><Alert.Content><Alert.Title>{t("clinic.research.review.saveFailed")}</Alert.Title></Alert.Content></Alert>
      ) : null}
      {mutation.isSuccess ? <p role="status">{t("clinic.research.review.recorded")}</p> : null}
      <Tooltip>
        <Button onPress={record} className="justify-self-start"
          isDisabled={!choice || !reason || (choice === classify && !cell) || mutation.isPending}>
          <FaIcon icon="check" aria-hidden="true" />
          {t("clinic.research.review.record")}
        </Button>
        <Tooltip.Content>{t("clinic.research.review.record")}</Tooltip.Content>
      </Tooltip>
    </div>
  );
}

function ResearchEvidenceSearch({ caseId }: { caseId: string }) {
  const { t, locale } = useLocalizedText();
  const [query, setQuery] = useState("");
  const [matches, setMatches] = useState<ClinicResearchEvidenceLocationResponse[]>();
  const [failed, setFailed] = useState(false);
  const [pending, setPending] = useState(false);
  const active = useRef<AbortController | null>(null);
  useEffect(() => () => active.current?.abort(), []);

  async function search() {
    const term = query.trim();
    if (!term || active.current) return;
    const controller = new AbortController();
    active.current = controller;
    setPending(true);
    setFailed(false);
    setMatches(undefined);
    try {
      const result = await clinicSearchResearchReviewEvidence(caseId, { query: term }, undefined, controller.signal);
      if (!controller.signal.aborted) setMatches(result);
    } catch {
      if (!controller.signal.aborted) setFailed(true);
    } finally {
      active.current = null;
      if (!controller.signal.aborted) setPending(false);
    }
  }

  return (
    <form className="grid gap-2" onSubmit={event => { event.preventDefault(); void search(); }}>
      <Label htmlFor={caseId}>{t("clinic.research.review.evidence.label")}</Label>
      <div className="flex flex-wrap gap-2">
        <Input id={caseId} value={query} onChange={event => setQuery(event.target.value)} />
        <Button type="submit" variant="secondary" isDisabled={pending || !query.trim()}>
          {t("clinic.research.review.evidence.search")}
        </Button>
      </div>
      {pending ? <p role="status">{t("clinic.research.review.evidence.searching")}</p> : null}
      {failed ? <p role="alert">{t("clinic.research.unavailable")}</p> : null}
      {matches?.length === 0 ? <p role="status">{t("clinic.research.review.evidence.empty")}</p> : null}
      {matches?.length ? (
        <ul className="grid gap-1">
          {matches.map(location => (
            <li key={JSON.stringify(location)}>
              {t("clinic.research.review.evidence.location", {
                kind: t(`clinic.research.review.evidence.kinds.${location.sourceKind}`),
                passage: new Intl.NumberFormat(locale).format(Number(location.passage) + 1),
              })} <bdi>{location.sourceId}</bdi>
            </li>
          ))}
        </ul>
      ) : null}
    </form>
  );
}

function ReviewSelect({ label, value, options, onChange, disabled }: {
  label: string;
  value?: string;
  options: readonly { id: string; label: string }[];
  onChange: (value: string | undefined) => void;
  disabled: boolean;
}) {
  return (
    <Select aria-label={label} value={value ?? null} isDisabled={disabled}
      onChange={next => onChange(next == null ? undefined : String(next))}>
      <Label>{label}</Label>
      <Select.Trigger><Select.Value /><Select.Indicator /></Select.Trigger>
      <Select.Popover>
        <ListBox>
          {options.map(option => (
            <ListBox.Item key={option.id} id={option.id} textValue={option.label}>
              {option.label}<ListBox.ItemIndicator />
            </ListBox.Item>
          ))}
        </ListBox>
      </Select.Popover>
    </Select>
  );
}
