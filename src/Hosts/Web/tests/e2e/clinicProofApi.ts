import type { Page } from "@playwright/test";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { authenticationAntiforgeryGet } from "../../shared/auth/src/api/generated/authentication/authentication";
import { REQUEST_ID_HEADER, TENANT_HOST_HEADER } from "../../shared/api-client/src/apiFetch";
import { generatedOperationPath } from "./generatedOperationPath";

export type ApiReply = { status: number; body: unknown };

export async function callApi(page: Page, method: string, path: string, body?: unknown): Promise<ApiReply> {
  return page.evaluate(async ({ method, path, body, antiforgery, tenantHeader, requestIdHeader }) => {
    const headers: Record<string, string> = { [tenantHeader]: location.host };
    if (method !== "GET") {
      const response = await fetch(antiforgery, { credentials: "include", headers });
      if (!response.ok) return { status: response.status, body: null };
      const token = await response.json() as { headerName: string; requestToken: string };
      headers[token.headerName] = token.requestToken;
      headers[requestIdHeader] = `e2e-${crypto.randomUUID()}`;
      headers["Content-Type"] = "application/json";
    }
    const response = await fetch(path, {
      credentials: "include",
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const responseBody = await response.json().catch(() => null);
    return { status: response.status, body: responseBody };
  }, {
    method, path, body, antiforgery: generatedOperationPath(authenticationAntiforgeryGet),
    tenantHeader: TENANT_HOST_HEADER, requestIdHeader: REQUEST_ID_HEADER,
  });
}

export function sourceStringConstant(relativePath: string, memberName: string): string {
  const source = readFileSync(resolve(process.cwd(), "../../..", relativePath), "utf8");
  const expression = new RegExp(`\\bconst\\s+string\\s+${memberName}\\s*=\\s*"([^"]+)"\\s*;`, "g");
  const values = [...source.matchAll(expression)].map(match => match[1]);
  if (values.length !== 1 || !values[0])
    throw new Error(`Expected one source-owned C# string constant named ${memberName} in ${relativePath}.`);
  return values[0];
}

export function sourceEnumOrdinal(relativePath: string, enumName: string, memberName: string): number {
  const source = readFileSync(resolve(process.cwd(), "../../..", relativePath), "utf8");
  const body = new RegExp(`\\benum\\s+${enumName}\\s*\\{([^}]+)\\}`).exec(source)?.[1];
  if (!body) throw new Error(`Expected C# enum ${enumName} in ${relativePath}.`);
  let nextValue = 0;
  for (const entry of body.split(",").map(item => item.replace(/\/\/.*$/u, "").trim()).filter(Boolean)) {
    const [name, rawValue] = entry.split("=", 2).map(value => value.trim());
    if (name === memberName) return rawValue ? Number(rawValue) : nextValue;
    nextValue = rawValue ? Number(rawValue) + 1 : nextValue + 1;
  }
  throw new Error(`Expected enum member ${enumName}.${memberName} in ${relativePath}.`);
}
