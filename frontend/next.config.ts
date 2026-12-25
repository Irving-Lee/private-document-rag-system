import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  /* config options here */
  cacheComponents: true,
  // Docker image (ADR-0018): a self-contained server in .next/standalone.
  output: "standalone",
  partialPrefetching: true,
};

export default nextConfig;
