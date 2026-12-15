import type { NextConfig } from "next";
import { resolve } from "node:path";

const nextConfig: NextConfig = {
  output: "standalone",
  outputFileTracingRoot: resolve(process.cwd(), "../.."),
  // Node resolves ws's optional native addons and preserves its JavaScript fallback.
  serverExternalPackages: ["ws"],
};

export default nextConfig;
