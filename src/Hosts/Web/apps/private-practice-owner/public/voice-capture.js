// The owning AudioContext resamples the microphone to 24 kHz. Transfer 40 ms at a time.
class VoiceCapture extends AudioWorkletProcessor {
  frame = new Int16Array(960);
  index = 0;
  process(inputs) {
    for (const sample of inputs[0]?.[0] ?? []) {
      this.frame[this.index++] = Math.round(Math.max(-1, Math.min(1, sample)) * 32767);
      if (this.index === this.frame.length) {
        this.port.postMessage(this.frame.buffer, [this.frame.buffer]);
        this.frame = new Int16Array(960);
        this.index = 0;
      }
    }
    return true;
  }
}
// The controller loads this module by processor name.
registerProcessor(import.meta.url.split("/").pop().split(".")[0], VoiceCapture);
