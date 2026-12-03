"use client";

import { createContext, useContext, type ReactNode } from "react";
import type { PresentedRecord } from "./presentedData";

/**
 * What the app that owns the record kinds supplies to presented surfaces: localized labels and how a record
 * opens. Intelligence renders the components; the app owns its kinds, their labels and their screens.
 */
export interface PresentedSurfaceAppearance {
  /** The localized label of a field of a record kind; falls back to the field name. */
  fieldLabel(kind: string, field: string): string;
  /** The localized label of a status value of a record kind. */
  statusLabel?(kind: string, value: string): string;
  /** The Font Awesome icon name for a record kind, without the `fa-` prefix. */
  kindIcon?(kind: string): string;
  /** Status presentation supplied by the app that owns the record. */
  recordStatus?(record: PresentedRecord): {
    field: string;
    label: string;
    icon: string;
    color: "default" | "warning" | "success";
  } | undefined;
  /** Opens a record's screen; records of kinds it returns false for are shown without an action. */
  canOpen?(record: PresentedRecord): boolean;
  openRecord?(record: PresentedRecord): void;
  /** Uses a record field as the visible title when its stored title is secondary context. */
  primaryField?(record: PresentedRecord): string | undefined;
  /** Localized label for the stored title when a primary field replaces it. */
  titleDetailLabel?(record: PresentedRecord): string | undefined;
  identityFields?(record: PresentedRecord): readonly string[];
  /** Adds record fields to the details even when the surface did not request them explicitly. */
  detailFields?(record: PresentedRecord): readonly string[];
  /** Overrides default formatting for app-owned field types such as a localized time of day. */
  formatField?(record: PresentedRecord, field: string): string | null | undefined;
  missingIdentityLabel?: string;
  selection?(record: PresentedRecord): { label: string; selectedLabel: string; actionLabel?: string; selected: boolean } | undefined;
  /** Opens the full screen behind a shortened list of the given kind. */
  showAll?(kind: string): void;
}

const fallbackAppearance: PresentedSurfaceAppearance = { fieldLabel: (_kind, field) => field };

const PresentedSurfaceAppearanceContext = createContext<PresentedSurfaceAppearance>(fallbackAppearance);

export function PresentedSurfaceAppearanceProvider({ value, children }: { value: PresentedSurfaceAppearance; children: ReactNode }) {
  return <PresentedSurfaceAppearanceContext.Provider value={value}>{children}</PresentedSurfaceAppearanceContext.Provider>;
}

export function usePresentedSurfaceAppearance(): PresentedSurfaceAppearance {
  return useContext(PresentedSurfaceAppearanceContext);
}
