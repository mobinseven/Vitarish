export async function register() {
  if (process.env.NEXT_RUNTIME === "nodejs" && process.env.DARMAN_VOICE_ENABLED === "true") {
    const { listenForVoice } = await import("./voice");
    listenForVoice(Number(process.env.DARMAN_VOICE_PORT));
  }
}
