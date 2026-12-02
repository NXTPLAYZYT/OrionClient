import type { Issue, Severity, Category } from "./types";
import { issuesA } from "./issues-a";
import { issuesB } from "./issues-b";

export type { Issue, Severity, Category };

export const ALL_ISSUES: Issue[] = [...issuesA, ...issuesB];

export const SEVERITY_ORDER: Severity[] = ["Critical", "High", "Medium", "Low"];

export const SEVERITY_COUNT: Record<Severity, number> = {
  Critical: ALL_ISSUES.filter((i) => i.severity === "Critical").length,
  High: ALL_ISSUES.filter((i) => i.severity === "High").length,
  Medium: ALL_ISSUES.filter((i) => i.severity === "Medium").length,
  Low: ALL_ISSUES.filter((i) => i.severity === "Low").length,
};

export const CATEGORIES: Category[] = [
  "Security",
  "Compile Error",
  "Logic Bug",
  "Async Bug",
  "Threading",
  "Resource Leak",
  "Performance",
  "Code Quality",
  "Docs & Config",
];

export const REPO_INFO = {
  name: "OrionClient",
  owner: "NXTPLAYZYT",
  url: "https://github.com/NXTPLAYZYT/OrionClient",
  version: "1.1.9",
  commit: "0aeed41",
  commitUrl: "https://github.com/NXTPLAYZYT/OrionClient/commit/0aeed41a47381c628f32dd6e75d1b8382841f18d",
  license: "MIT (+ Bloxstrap)",
  basedOn: "https://github.com/bloxstraplabs/bloxstrap",
  csharpFiles: 280,
  linesOfCode: 29190,
  features: 27,
  auditedAt: "2026-12-02",
  buildCmd: "dotnet build OrionClient.sln -c Release",
};
