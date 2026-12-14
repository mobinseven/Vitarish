export const capture = "voice-capture";
export const sampleRate = 24000;

let owner: object | undefined;

export function acquireMicrophone(client: object) {
  if (owner && owner !== client) throw new Error("Microphone in use");
  owner = client;
}

export function releaseMicrophone(client: object) {
  if (owner === client) owner = undefined;
}
