import { readFile, writeFile } from "node:fs/promises";

const source = path => readFile(new URL(path, import.meta.url), "utf8");
const metadata = await source("../../../Modules/Base/Core/Endpoints/QueryDependencies.cs");
const extension = metadata.match(/public const string ExtensionName = "([^"]+)";/)?.[1];
if (!extension) throw new Error("Cannot resolve the query dependency extension.");

const resources = new Map();
for (const path of [
  "../../../Modules/Appointments/Contracts/AppointmentResources.cs",
  "../../../Apps/Clinic/Contracts/ClinicResources.cs",
]) {
  const text = await source(path);
  const fields = [...text.matchAll(/public const string (\w+) = "([a-z.]+)";/g)];
  if (!fields.length || fields.length !== text.match(/public const string/g)?.length)
    throw new Error("Unrecognized resource declaration in " + path);
  for (const [, name, value] of fields) {
    if (resources.has(value) || [...resources.values()].includes(name))
      throw new Error("Duplicate query resource " + name);
    resources.set(value, name);
  }
}

// Web Docker contexts contain only the Web host, so ship this derived contract with the specs.
const target = new URL("../src/api/specs/clinic-query-contract.json", import.meta.url);
const output = JSON.stringify({ extension, resources: Object.fromEntries(resources) }, null, 2) + "\n";
if (!process.argv.includes("--write")) {
  if ((await readFile(target, "utf8")).replaceAll("\r\n", "\n") !== output)
    throw new Error("Run node scripts/generate-clinic-query-contract.mjs --write from the Web host.");
} else {
  await writeFile(target, output);
}
