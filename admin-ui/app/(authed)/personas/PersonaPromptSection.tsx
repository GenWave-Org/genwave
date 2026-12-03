"use client";

import Link from "next/link";
import { useEffect, useState, type ReactNode } from "react";
import { Skeleton } from "@/components/ui/skeleton";
import { toast } from "@/components/ui/toast";
import { fetchPersonaPrompt, type PersonaPromptResponse } from "@/lib/persona-prompt-api";

interface PersonaPromptSectionProps {
  personaId: number;
  personaName: string;
}

type FetchStatus = { kind: "loading" } | { kind: "loaded"; response: PersonaPromptResponse } | { kind: "error" };

/**
 * gh-#273: the system prompt every break of this DJ shares, read-only. The host builds it with the same code the writer uses;
 * what each break adds on top is listed in plain words below it, and the Booth log has every full prompt as sent.
 */
export function PersonaPromptSection({ personaId, personaName }: PersonaPromptSectionProps): ReactNode {
  const [status, setStatus] = useState<FetchStatus>({ kind: "loading" });

  useEffect(() => {
    let cancelled = false;
    async function load(): Promise<void> {
      try {
        const response = await fetchPersonaPrompt(personaId);
        if (!cancelled) setStatus({ kind: "loaded", response });
      } catch {
        if (!cancelled) {
          setStatus({ kind: "error" });
          toast.error(`Unable to load the prompt for "${personaName}" — check your connection`);
        }
      }
    }
    void load();
    return () => {
      cancelled = true;
    };
  }, [personaId, personaName]);

  return (
    <div role="region" aria-label={`Prompt for ${personaName}`} className="flex flex-col gap-3">
      <p className="text-[0.82rem] text-mute">
        The instructions the language model gets on every break for {personaName}. Read-only: edit the DJ to
        change it.
      </p>

      {status.kind === "loading" && (
        <div className="flex flex-col gap-2">
          <Skeleton className="h-4 w-full" />
          <Skeleton className="h-4 w-full" />
        </div>
      )}

      {status.kind === "error" && <p className="text-[0.85rem] text-mute">Prompt — unavailable</p>}

      {status.kind === "loaded" && (
        <>
          <pre
            aria-label={`System prompt for ${personaName}`}
            className="max-h-[24rem] overflow-auto whitespace-pre-wrap break-words rounded-[6px] border border-line bg-surface p-3 font-mono text-[0.78rem] leading-relaxed text-ink"
          >
            {status.response.systemPrompt}
          </pre>
          <div className="text-[0.82rem] text-mute">
            <p>Each break also adds:</p>
            <ul className="mt-1 list-disc pl-5">
              <li>
                {status.response.quirkCount > 0
                  ? `A few of this DJ's ${status.response.quirkCount} quirks, picked for that break`
                  : "Quirks, when the DJ has any (this one has none)"}
              </li>
              <li>Lines the DJ said lately, so it doesn&rsquo;t repeat them</li>
              <li>Things the DJ must never mention, and sometimes a nudge to say its own name</li>
              <li>The day and time of day</li>
            </ul>
            <p className="mt-2">
              The{" "}
              <Link href="/booth-log" className="text-accent underline underline-offset-2">
                Booth log
              </Link>{" "}
              shows each full prompt as it was sent.
            </p>
          </div>
        </>
      )}
    </div>
  );
}
