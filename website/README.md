# OrionClient Website & Code Audit Report

The official website for [OrionClient](https://github.com/NXTPLAYZYT/OrionClient) - a custom Windows Roblox launcher and client optimizer built on [Bloxstrap](https://github.com/bloxstraplabs/bloxstrap) - including a full automated source-code audit of the launcher.

**80 findings** across the codebase (280 C# files, ~29,000 lines): security risks, compile errors, logic bugs, async/threading issues, resource leaks and code-quality problems - each with the exact code, an explanation, and a recommended fix.

This site lives in the `website/` folder of this repository, on the `website` branch.

## Deploy to Vercel

1. Go to [vercel.com/new](https://vercel.com/new) and import `NXTPLAYZYT/OrionClient`.
2. Set **Root Directory** to `website`.
3. Framework preset: **Next.js** (auto-detected). No environment variables needed.
4. Click **Deploy**.

## Run locally

```bash
cd website
npm install
npm run dev
```

Open [http://localhost:3000](http://localhost:3000).

## Tech stack

- **Next.js 16** (App Router) + **TypeScript 5**
- **Tailwind CSS 4** + **shadcn/ui** components
- **Framer Motion** animations, **Lucide** icons

## Structure

```
website/
├── src/
│   ├── app/                  # layout, page, global styles
│   ├── components/
│   │   ├── site/             # hero, features, audit overview, audit report, footer
│   │   └── ui/               # shadcn/ui primitives (badge, button, input, select)
│   ├── data/                 # audit findings dataset (80 issues, deduplicated)
│   └── lib/                  # cn() utility
└── public/                   # logo, robots.txt
```

## Updating the audit data

All findings live in `src/data/issues-a.ts` (Critical/High/Medium) and `src/data/issues-b.ts` (Low). Edit those files to add, update or remove findings - the stats, filters and cards all derive from them automatically.

---

MIT License. OrionClient is a project by [NXTPLAYZYT](https://github.com/NXTPLAYZYT).
