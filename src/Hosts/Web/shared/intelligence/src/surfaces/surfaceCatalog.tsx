"use client";

import { Button, Tooltip } from "@heroui/react";
import { Chip } from "@heroui/react";
import { ItemCard, PressableFeedback } from "@heroui-pro/react";
import { BarChart } from "@heroui-pro/react/bar-chart";
import { KPI } from "@heroui-pro/react/kpi";
import { Catalog, type ComponentApi } from "@a2ui/web_core";
import { createComponentImplementation, useSignalValue, type ReactComponentImplementation } from "@a2ui/react";
import { formatNumber, useLocalizedText } from "@vitarish/localization";
import { FaIcon } from "@vitarish/ui";
import { useEffect, useMemo, type ReactNode } from "react";
import catalogDocument from "./assistant-catalog.json";
import { usePresentedSurfaceAppearance } from "./PresentedSurfaceContext";
import { asPresentedResult, formatPresentedValue, type PresentedRecord } from "./presentedData";

/** Rows a list shows before it links to the full screen; inline cards never scroll inside. */
export const presentedListLimit = 5;

/** Fields a card or row shows at most (inline card guidance: two or three facts). */
const presentedFieldLimit = 3;

type Props = Record<string, unknown>;
type Render = (props: { props: Props; buildChild: (id: string) => ReactNode }) => ReactNode;

function useRecordText(record: PresentedRecord, fields: readonly string[]) {
  const { locale } = useLocalizedText();
  const appearance = usePresentedSurfaceAppearance();
  const status = (value: string) => appearance.statusLabel?.(record.kind, value) ?? value;
  const valueFor = (field: string) => {
    const formatted = appearance.formatField?.(record, field);
    return formatted === undefined ? formatPresentedValue(record.fields[field], locale, status) : formatted;
  };
  const storedTitle = formatPresentedValue(record.title, locale, status);
  const primaryField = appearance.primaryField?.(record);
  const primaryValue = primaryField ? valueFor(primaryField) : null;
  const title = primaryField
    ? primaryValue ?? `${appearance.fieldLabel(record.kind, primaryField)}: ${appearance.missingIdentityLabel ?? ""}`
    : storedTitle ?? "";
  const identityFields = (appearance.identityFields?.(record) ?? []).filter((field) => field !== primaryField);
  const identity = identityFields.map((field) => {
    const value = valueFor(field) ?? appearance.missingIdentityLabel;
    return `${appearance.fieldLabel(record.kind, field)}: ${value}`;
  });
  const titleDetailLabel = appearance.titleDetailLabel?.(record);
  const titleDetail = primaryField && titleDetailLabel && storedTitle ? [`${titleDetailLabel}: ${storedTitle}`] : [];
  const detailFields = appearance.detailFields?.(record) ?? [];
  const recordStatus = appearance.recordStatus?.(record);
  const factFields = [...detailFields, ...fields].filter((field, index, all) =>
    field !== primaryField && field !== recordStatus?.field && !identityFields.includes(field) && all.indexOf(field) === index);
  const facts = [...titleDetail, ...factFields.slice(0, presentedFieldLimit).flatMap((field) => {
    const value = valueFor(field);
    return value ? [`${appearance.fieldLabel(record.kind, field)}: ${value}`] : [];
  })];
  return { title, identity, facts, recordStatus };
}

function stringList(value: unknown): string[] {
  return Array.isArray(value) ? value.filter((item): item is string => typeof item === "string") : [];
}

function RecordRow({ record, fields, variant }: { record: PresentedRecord; fields: readonly string[]; variant: "outline" | "secondary" }) {
  const { t } = useLocalizedText();
  const appearance = usePresentedSurfaceAppearance();
  const { title, identity, facts, recordStatus } = useRecordText(record, fields);
  const selection = appearance.selection?.(record);
  const openable = Boolean(appearance.openRecord) && (appearance.canOpen?.(record) ?? true);
  const isPrimaryFieldRecord = Boolean(appearance.primaryField?.(record));
  const icon = appearance.kindIcon?.(record.kind) ?? "file-lines";
  const detailClassName = identity.length > 0 || selection?.actionLabel ? "w-full! whitespace-normal! [overflow-wrap:anywhere]" : undefined;
  const content = (
    <>
      {openable ? <PressableFeedback.Highlight /> : null}
      <ItemCard.Icon className={recordStatus?.color === "warning" ? "bg-warning-soft text-warning" : recordStatus?.color === "success" ? "bg-success-soft text-success" : "bg-surface-secondary"}>
        <FaIcon icon={recordStatus?.icon ?? icon} aria-hidden="true" />
      </ItemCard.Icon>
      <ItemCard.Content>
        <ItemCard.Title className={isPrimaryFieldRecord ? "w-full! whitespace-normal! [overflow-wrap:anywhere] text-base font-semibold" : undefined}>{title}</ItemCard.Title>
        {recordStatus ? <ItemCard.Description>{recordStatus.label}</ItemCard.Description> : null}
        {identity.length > 0 ? <ItemCard.Description className={detailClassName}>{identity.join(" · ")}</ItemCard.Description> : null}
        {facts.length > 0 ? <ItemCard.Description className={detailClassName}>{facts.join(" · ")}</ItemCard.Description> : null}
      </ItemCard.Content>
      {selection && (selection.selected || selection.actionLabel) ? (
        <ItemCard.Action className="shrink-0 max-sm:basis-full max-sm:ms-0! max-sm:ps-0!">
          <Chip color="accent" size="sm" variant="soft">
            <FaIcon icon={selection.selected ? "check" : "hand-pointer"} aria-hidden="true" />
            <Chip.Label>{selection.selected ? selection.selectedLabel : selection.actionLabel}</Chip.Label>
          </Chip>
        </ItemCard.Action>
      ) : null}
    </>
  );
  if (!openable) {
    return <ItemCard className="w-full" variant={variant}>{content}</ItemCard>;
  }
  return (
    <Tooltip delay={400}>
      <ItemCard<"button">
        className={`relative min-h-20 w-full cursor-[var(--cursor-interactive)] overflow-hidden text-start hover:bg-surface-secondary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent aria-pressed:border-accent aria-pressed:bg-accent-soft ${selection?.selected ? "max-sm:flex-wrap hover:bg-accent-soft" : selection?.actionLabel ? "max-sm:flex-wrap" : ""}`}
        variant={isPrimaryFieldRecord ? "default" : selection ? "outline" : variant}
        aria-pressed={selection?.selected}
        data-selected-record={selection?.selected ? record.reference : undefined}
        aria-label={selection ? undefined : t("intelligence.surface.openRecord", { title })}
        render={(props) => (
          <button
            type="button"
            {...props}
            onClick={(event) => {
              props.onClick?.(event);
              appearance.openRecord?.(record);
            }}
          />
        )}
      >
        {content}
      </ItemCard>
      <Tooltip.Content>{selection ? (selection.selected ? selection.selectedLabel : selection.label) : t("intelligence.surface.openRecordTooltip")}</Tooltip.Content>
    </Tooltip>
  );
}

const renderers: Record<string, Render> = {
  Column: ({ props, buildChild }) => (
    <div className="flex w-full flex-col gap-3">{stringList(props.children).map((id) => <div key={id}>{buildChild(id)}</div>)}</div>
  ),
  Heading: ({ props }) => <h3 className="text-base font-semibold text-foreground">{String(props.text ?? "")}</h3>,
  Caption: ({ props }) => <p className="text-sm text-muted">{String(props.text ?? "")}</p>,
  RecordCard: function RecordCardView({ props }) {
    const result = asPresentedResult(props.result);
    const index = typeof props.index === "number" ? props.index : 0;
    const record = result?.records[index];
    return record ? <RecordRow record={record} fields={stringList(props.fields)} variant="outline" /> : null;
  },
  RecordList: function RecordListView({ props }) {
    const { t, locale } = useLocalizedText();
    const appearance = usePresentedSurfaceAppearance();
    const result = asPresentedResult(props.result);
    if (!result || result.records.length === 0) return null;
    const shown = result.records.slice(0, presentedListLimit);
    const shortened = result.hasMore || result.records.length > shown.length;
    return (
      <div className="flex w-full flex-col gap-2">
        <ul className="flex flex-col gap-2">
          {shown.map((record, index) => (
            <li key={`${index}:${record.reference}`}><RecordRow record={record} fields={stringList(props.fields)} variant="secondary" /></li>
          ))}
        </ul>
        {shortened ? (
          <p className="text-sm text-muted">
            {result.records.length > shown.length && !result.hasMore
              ? t("intelligence.surface.moreCount", { count: formatNumber(result.records.length - shown.length, locale) })
              : t("intelligence.surface.moreExist")}
          </p>
        ) : null}
        {shortened && appearance.showAll ? (
          <Tooltip delay={400}>
            <Button className="self-start" size="sm" variant="ghost" onPress={() => appearance.showAll?.(result.kind)}>
              <FaIcon icon="list" aria-hidden="true" />
              {t("intelligence.surface.showAll")}
            </Button>
            <Tooltip.Content>{t("intelligence.surface.showAllTooltip")}</Tooltip.Content>
          </Tooltip>
        ) : null}
      </div>
    );
  },
  Metric: function MetricView({ props }) {
    const appearance = usePresentedSurfaceAppearance();
    const result = asPresentedResult(props.result);
    const field = typeof props.field === "string" ? props.field : "";
    const value = result?.records[0]?.fields[field]?.value;
    if (!result || typeof value !== "number") return null;
    return (
      <KPI className="w-full">
        <KPI.Header>
          <KPI.Title>{appearance.fieldLabel(result.kind, field)}</KPI.Title>
        </KPI.Header>
        <KPI.Content>
          <KPI.Value maximumFractionDigits={0} value={value} />
        </KPI.Content>
      </KPI>
    );
  },
  BarChart: function BarChartView({ props }) {
    const { t, locale, direction } = useLocalizedText();
    const rtl = direction === "rtl";
    const appearance = usePresentedSurfaceAppearance();
    const result = asPresentedResult(props.result);
    const field = typeof props.field === "string" ? props.field : "";
    if (!result) return null;
    const series = result.records.flatMap((record) => {
      const value = record.fields[field]?.value;
      return typeof value === "number" ? [{ label: formatPresentedValue(record.title, locale) ?? "", value }] : [];
    });
    if (series.length === 0) return null;
    const metric = appearance.fieldLabel(result.kind, field);
    return (
      <div className="w-full" role="img" aria-label={t("intelligence.surface.chartLabel", { metric })}>
        <BarChart data={series} height={200}>
          <BarChart.Grid vertical={false} />
          {/* Right-to-left readers read time from right to left, with the value axis on the right. */}
          <BarChart.XAxis dataKey="label" tickMargin={8} reversed={rtl} />
          <BarChart.YAxis width={40} allowDecimals={false} orientation={rtl ? "right" : "left"} tickFormatter={(value: number) => formatNumber(value, locale)} />
          <BarChart.Bar dataKey="value" name={metric} fill="var(--accent)" radius={[6, 6, 0, 0]} maxBarSize={40} isAnimationActive={false} />
          <BarChart.Tooltip content={<BarChart.TooltipContent />} formatter={(value) => formatNumber(Number(value), locale)} />
        </BarChart>
        <dl className="sr-only">
          {series.map((point, index) => <div key={`${index}:${point.label}`}><dt>{point.label}</dt><dd>{formatNumber(point.value, locale)}</dd></div>)}
        </dl>
      </div>
    );
  },
};

interface BoundViewProps {
  props: Props;
  buildChild: (id: string) => ReactNode;
  context: { dataContext: { resolveSignal<V>(value: unknown): Parameters<typeof useSignalValue<V>>[0] } };
}

/** The catalog accepts `path` or `@path`; the v1.0 resolver reads `@path`. Anything else binds nothing. */
function asBinding(value: unknown): unknown {
  if (typeof value !== "object" || value === null) return null;
  const binding = value as { path?: unknown; "@path"?: unknown };
  const path = binding["@path"] ?? binding.path;
  return typeof path === "string" ? { "@path": path } : null;
}

/**
 * Resolves a component's `result` binding to the server-filled value in the surface's data model. Catalog data
 * props are data bindings only, so the bound value is always what the server read, never model text.
 */
function BoundView({ props, buildChild, context, render }: BoundViewProps & { render: Render }) {
  const signal = useMemo(() => context.dataContext.resolveSignal<unknown>(asBinding(props.result)), [context, props.result]);
  const result = useSignalValue(signal);
  const unbound = props.result !== undefined && asPresentedResult(result) === null;
  useEffect(() => {
    if (unbound) console.error("A presented surface component's result binding resolved to no data.", props.result);
  }, [unbound, props.result]);
  return <>{render({ props: props.result === undefined ? props : { ...props, result }, buildChild })}</>;
}

let reactCatalog: Catalog<ReactComponentImplementation> | null = null;

/**
 * The Vitarish assistant catalog with its React implementations. The component schemas come from the one
 * Intelligence-owned catalog document, so the renderer accepts exactly what the agent runtime validated.
 */
export function presentedSurfaceCatalog(): Catalog<ReactComponentImplementation> {
  if (reactCatalog) return reactCatalog;
  const document = Catalog.fromJson(catalogDocument as Record<string, unknown>);
  const implementations = [...document.components.values()].map((api) => {
    const render = renderers[api.name];
    if (!render) throw new Error(`The assistant catalog component ${api.name} has no renderer.`);
    return createComponentImplementation(api as ComponentApi, (({ props, buildChild, context }: BoundViewProps) =>
      <BoundView props={props} buildChild={buildChild} context={context} render={render} />) as never);
  });
  reactCatalog = new Catalog<ReactComponentImplementation>(document.id, document.protocolVersion, implementations);
  return reactCatalog;
}

export const presentedSurfaceCatalogId: string = catalogDocument.catalogId;
