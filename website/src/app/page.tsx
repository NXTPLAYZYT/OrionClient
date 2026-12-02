import { Hero } from "@/components/site/hero";
import { Features } from "@/components/site/features";
import { AuditOverview } from "@/components/site/audit-overview";
import { AuditReport } from "@/components/site/audit";
import { Footer } from "@/components/site/footer";
import { ALL_ISSUES } from "@/data/issues";

export default function Home() {
  return (
    <div className="min-h-screen flex flex-col bg-zinc-950 text-zinc-100">
      <main className="flex-1">
        <Hero />
        <Features />
        <AuditOverview />
        <section className="mx-auto w-full max-w-6xl px-4 pb-20 sm:px-6">
          <AuditReport issues={ALL_ISSUES} />
        </section>
      </main>
      <Footer />
    </div>
  );
}
