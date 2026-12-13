const capabilitiesSuffix = "/capabilities";

export function audioSocketUrl(
  capabilityPath: string,
  suffix: string,
  apiBaseUrl = process.env.NEXT_PUBLIC_API_BASE_URL ?? "",
  locationOrigin = typeof window === "undefined" ? "" : window.location.origin,
): string {
  if (!locationOrigin && !apiBaseUrl) {
    throw new Error("A browser origin is required for live audio.");
  }

  if (!capabilityPath.endsWith(capabilitiesSuffix)) {
    throw new Error("The generated live audio capability route is invalid.");
  }

  const socketPath = capabilityPath.slice(0, -capabilitiesSuffix.length) + suffix;
  const base = (apiBaseUrl.trim() || locationOrigin).replace(/\/$/u, "");
  const url = new URL(`${base}${socketPath}`, locationOrigin || undefined);
  if (url.protocol === "https:") url.protocol = "wss:";
  else if (url.protocol === "http:") url.protocol = "ws:";
  else throw new Error("Live audio requires an HTTP or HTTPS API origin.");
  return url.toString();
}
