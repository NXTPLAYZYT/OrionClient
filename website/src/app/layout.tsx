import type { Metadata } from "next";
import { Geist, Geist_Mono } from "next/font/google";
import "./globals.css";

const geistSans = Geist({
  variable: "--font-geist-sans",
  subsets: ["latin"],
});

const geistMono = Geist_Mono({
  variable: "--font-geist-mono",
  subsets: ["latin"],
});

export const metadata: Metadata = {
  title: "OrionClient - Code Audit Report",
  description:
    "OrionClient: a custom Windows Roblox launcher and client optimizer built on Bloxstrap. Full automated source-code audit - 80 findings across security, logic, async, threading and performance.",
  keywords: [
    "OrionClient",
    "Roblox launcher",
    "Bloxstrap",
    "code audit",
    "C#",
    ".NET 8",
    "WPF",
  ],
  authors: [{ name: "NXTPLAYZYT" }],
  openGraph: {
    title: "OrionClient - Code Audit Report",
    description:
      "Every bug, security risk and code smell found in the OrionClient source code.",
    siteName: "OrionClient",
    type: "website",
  },
  twitter: {
    card: "summary_large_image",
    title: "OrionClient - Code Audit Report",
    description:
      "Every bug, security risk and code smell found in the OrionClient source code.",
  },
};

export default function RootLayout({
  children,
}: Readonly<{
  children: React.ReactNode;
}>) {
  return (
    <html lang="en" className="dark" suppressHydrationWarning>
      <body
        className={`${geistSans.variable} ${geistMono.variable} antialiased bg-background text-foreground`}
      >
        {children}
      </body>
    </html>
  );
}
