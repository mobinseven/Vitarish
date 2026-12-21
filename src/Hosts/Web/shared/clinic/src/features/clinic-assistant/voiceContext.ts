import { createContext } from "react";

export interface VoiceWorkspace {
  focus: (patient?: string) => void;
}

export const VoiceWorkspaceContext = createContext<VoiceWorkspace | null>(null);
