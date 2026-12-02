export type Severity = "Critical" | "High" | "Medium" | "Low";

export type Category =
  | "Security"
  | "Compile Error"
  | "Logic Bug"
  | "Async Bug"
  | "Threading"
  | "Resource Leak"
  | "Performance"
  | "Code Quality"
  | "Docs & Config";

export interface Issue {
  id: number;
  title: string;
  severity: Severity;
  category: Category;
  file: string;
  line: string;
  problem: string;
  fix: string;
  code?: string;
}
