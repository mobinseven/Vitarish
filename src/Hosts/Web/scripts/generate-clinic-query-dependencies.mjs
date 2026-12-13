import { existsSync } from "node:fs";
import { readFile, writeFile } from "node:fs/promises";

// Full checkouts verify the generated manifest. Web-only image builds use the verified copy.
if (existsSync(new URL("../../../Modules/", import.meta.url))) {
  await import("./generate-clinic-query-contract.mjs");
}

const source = path => readFile(new URL(path, import.meta.url), "utf8");
const contract = JSON.parse(await source("../src/api/specs/clinic-query-contract.json"));
const extension = contract.extension;
const resources = new Map(Object.entries(contract.resources));

if (!/^x-[a-z-]+$/.test(extension) || !resources.size ||
    new Set(resources.values()).size !== resources.size ||
    [...resources.values()].some(name => typeof name !== "string" || !/^[A-Z][a-zA-Z0-9]*$/.test(name)))
  throw new Error("Invalid generated Clinic query contract.");

const spec = JSON.parse(await source("../src/api/specs/Main_clinic.json"));
const generated = "../shared/clinic/src/api/generated/clinic/";
const client = await source(generated + "clinic.ts");
const bindings = new Map();
for (const path of Object.values(spec.paths)) {
  for (const operation of Object.values(path)) {
    const reads = operation?.[extension];
    if (reads === undefined) continue;
    const id = operation.operationId;
    if (!/^[A-Z][A-Za-z0-9]+$/.test(id) || bindings.has(id) ||
        !client.includes("export const get" + id + "QueryKey ="))
      throw new Error("Missing or duplicate generated query factory for " + id);
    if (!Array.isArray(reads) || !reads.length || new Set(reads).size !== reads.length ||
        reads.some(resource => !resources.has(resource)))
      throw new Error("Invalid query dependencies for " + id);
    bindings.set(id, reads.map(value => "resources." + resources.get(value)));
  }
}
if (!bindings.size) throw new Error("No Clinic read metadata. Regenerate Main OpenAPI.");
const ids = [...bindings.keys()].sort();
const lines = [
  "// Generated from Main OpenAPI and resource contracts. Do not edit.",
  "import {",
  ...ids.map(id => "  get" + id + "QueryKey,"),
  '} from "./clinic";',
  "",
  "export const resources = {",
  ...[...resources].map(([value, name]) => "  " + name + ": " + JSON.stringify(value) + ","),
  "} as const;",
  "",
  "export function clinicQueryDependencies() {",
  "  return {",
  ...ids.map(id => "    " + id + ": { prefix: get" + id + "QueryKey(), reads: [" + bindings.get(id).join(", ") + "] },"),
  "  } as const;",
  "}",
  "",
];
await writeFile(new URL(generated + "queryDependencies.ts", import.meta.url), lines.join("\n"));
