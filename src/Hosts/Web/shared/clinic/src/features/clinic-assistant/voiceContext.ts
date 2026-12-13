import { createContext } from "react";
import type { ClinicAssistantReply } from "./hooks";

export interface VoiceWorkspace {
  focus: (patient?: string) => void;
  end: () => void;
  patientConversation: { current: { patient: string; id: string } | null };
  patientReply: { current: ((id: string, message: string, result: ClinicAssistantReply) => void) | null };
}

export const VoiceWorkspaceContext = createContext<VoiceWorkspace | null>(null);
