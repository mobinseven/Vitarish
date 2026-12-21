"use client";

import { createContext, useRef, type ReactNode, type RefObject } from "react";

type PatientChat = { patientId: string; conversationId: string };

export const PatientChatHistoryContext = createContext<RefObject<PatientChat | null> | null>(null);

export function PatientChatHistory({ children }: { children: ReactNode }) {
  const history = useRef<PatientChat | null>(null);
  return <PatientChatHistoryContext.Provider value={history}>{children}</PatientChatHistoryContext.Provider>;
}
