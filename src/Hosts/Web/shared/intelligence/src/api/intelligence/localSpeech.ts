import { acquireMicrophone, releaseMicrophone } from "./microphone";

interface Recognition {
  processLocally: boolean;
  lang: string;
  start(): void;
  abort(): void;
  onresult: (event: { results: SpeechRecognitionResultList }) => void;
  onerror: () => void;
  onend: () => void;
}

interface RecognitionConstructor {
  new(): Recognition;
  available?(options: { langs: string[]; processLocally: true }): Promise<string>;
}

/** One final utterance, using an already installed language pack. Never fall back to a network recognizer. */
export function listenLocally(language: string, listening: (value: boolean) => void, receive: (text: string) => void) {
  const browser = window as Window & {
    SpeechRecognition?: RecognitionConstructor;
    webkitSpeechRecognition?: RecognitionConstructor;
  };
  const Speech = browser.SpeechRecognition ?? browser.webkitSpeechRecognition;
  let recognizer: Recognition | undefined;
  let closed = false;
  const close = () => {
    if (closed) return;
    closed = true;
    window.clearTimeout(timeout);
    document.removeEventListener("visibilitychange", close);
    if (recognizer) {
      recognizer.abort();
      releaseMicrophone(recognizer);
    }
    listening(false);
  };
  const timeout = window.setTimeout(close, 12000);
  document.addEventListener("visibilitychange", close);
  const begin = async () => {
    if (!Speech?.available || document.hidden ||
        await Speech.available({ langs: [language], processLocally: true }) !== "available" || closed) return;
    const local = new Speech();
    if (!("processLocally" in local)) return;
    local.processLocally = true;
    if (!local.processLocally) return;
    local.lang = language;
    local.onerror = local.onend = close;
    local.onresult = ({ results }) => {
      if (closed || document.hidden || results.length !== 1 || !results[0].isFinal) return;
      const transcript = results[0][0]?.transcript;
      close();
      if (transcript) receive(transcript);
    };
    acquireMicrophone(local);
    recognizer = local;
    listening(true);
    local.start();
  };
  void begin().catch(close);
  return close;
}
