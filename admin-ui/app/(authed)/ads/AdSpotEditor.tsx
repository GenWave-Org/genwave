"use client";

import { useMemo, useState, type FormEvent, type ReactNode } from "react";
import * as Dialog from "@radix-ui/react-dialog";
import { Button } from "@/components/ui/button";
import { useRestoreFocus } from "@/lib/use-restore-focus";
import { updateAdSpot, type AdSpotDto, type AdSpotClearField, type AdSpotSaveBody, type AdVoicePlanEntry } from "@/lib/ads-api";
import { parseScriptTags } from "@/lib/ad-script-tags";
import { shortScriptWarning } from "@/lib/ad-script-length";
import type { SponsorRefDto } from "@/lib/sponsors-api";
import { BedPicker, type BedCandidate } from "../safe-content/BedPicker";
import { VoiceControl } from "../safe-content/VoiceControl";
import { FieldRow, FIELD_INPUT_CLASSES, FIELD_LABEL_CLASSES } from "./FieldRow";
import { SponsorPicker } from "./SponsorPicker";

const SPOT_SECONDS_OPTIONS = [15, 30, 60] as const;

export interface AdSpotEditorProps {
  /** The spot being edited (SPEC F162.1's "edit drafts") — the SpotWizard (PLAN T448) owns creating
   * a new one; this component only ever edits an already-committed row. */
  initial: AdSpotDto;
  /** Every sponsor the "Sponsor" picker offers (PLAN T447) — id/name/paused only. */
  sponsors: readonly SponsorRefDto[];
  onSaved: (spot: AdSpotDto) => void;
  onCancel: () => void;
}

function initialVoicesByTag(entries: readonly AdVoicePlanEntry[] | null): Record<string, string> {
  const byTag: Record<string, string> = {};
  if (entries === null) return byTag;
  for (const entry of entries) byTag[entry.tag] = entry.voiceId;
  return byTag;
}

/** A bed already on the row carries only its id (`AdSpotDto.bedMediaId`) — no title/artist, since
 * the Ads wire shape never joins the bed row's own metadata. `BedPicker`'s "selected" view falls
 * back to `#<id>` for a candidate with no title (its own `candidateLabel` remarks); this is that
 * fallback, not a defect — a fuller label would need a second `GET /api/media/{id}` this task's
 * scope doesn't call for. Picking a new bed (or clearing) always carries the real title. */
function initialBedCandidate(bedMediaId: number | null): BedCandidate | null {
  return bedMediaId === null ? null : { mediaId: bedMediaId, title: null, artist: null };
}

type SaveStatus =
  | { kind: "idle" }
  | { kind: "pending" }
  | { kind: "error"; detail: string; field?: string; ruleId?: string };

/**
 * Create/edit modal for one ad spot (SPEC F162.1; STORY-392 AC2; PLAN T404) — sponsor, title, brief,
 * script, a per-tag voice cast parsed from the script, spot length, and an optional bed via
 * `BedPicker`. Bespoke Radix `Dialog` markup, mirroring `gardener/FileActionDialog.tsx`'s own
 * reasoning: this content (six fields plus a variable-length voice cast) is wider than a yes/no
 * prompt, so it doesn't reuse `DialogShell`.
 *
 * Edits an existing spot only (`PATCH /api/ads/{id}`, If-Match from `initial.version`) — creating
 * one is the SpotWizard's own job (PLAN T448 ruling).
 *
 * `VoiceControl`/`BedPicker` are reused verbatim from `safe-content/` (PLAN T404's own judgment:
 * both already take plain props with no Safe-Content-specific coupling — `VoiceControl` already has
 * a second call site, `PersonasClient` — so this is the established reuse posture, not a fresh
 * page-scoped copy).
 *
 * <b>Clearing (gh-#670).</b> `PATCH /api/ads/{id}` reads a `null` field as "leave unchanged", so
 * emptying the brief or script, removing the bed, or putting every voice back to "Station default"
 * names that field in the body's `clear` list instead ({@link clearedFields}). Only a field that
 * was set when the dialog opened is ever named.
 */
export function AdSpotEditor({ initial, sponsors, onSaved, onCancel }: AdSpotEditorProps): ReactNode {
  const restoreFocus = useRestoreFocus("on-mount");

  const [sponsorId, setSponsorId] = useState<number | null>(initial.sponsorId);
  const [title, setTitle] = useState(initial.title);
  const [brief, setBrief] = useState(initial.brief ?? "");
  const [script, setScript] = useState(initial.script ?? "");
  const [spotSeconds, setSpotSeconds] = useState<number>(initial.spotSeconds);
  const [voicesByTag, setVoicesByTag] = useState<Record<string, string>>(() =>
    initialVoicesByTag(initial.voicePlan)
  );
  const [bed, setBed] = useState<BedCandidate | null>(initialBedCandidate(initial.bedMediaId));
  const [status, setStatus] = useState<SaveStatus>({ kind: "idle" });

  const tags = useMemo(() => parseScriptTags(script), [script]);
  const shortWarning = useMemo(() => shortScriptWarning(script, spotSeconds), [script, spotSeconds]);
  const isPending = status.kind === "pending";

  function handleVoiceChange(tag: string, voiceId: string): void {
    setVoicesByTag((prev) => {
      const next = { ...prev };
      if (voiceId === "") delete next[tag];
      else next[tag] = voiceId;
      return next;
    });
  }

  async function handleSubmit(e: FormEvent<HTMLFormElement>): Promise<void> {
    e.preventDefault();

    const trimmedTitle = title.trim();
    // PLAN T447 ruling: the sponsor check runs before the title check (mirrors
    // `AdsController.Create`'s own order — sponsorId first, then title) — plain wording rather
    // than the server's literal "sponsorId is required." (gh-#707: no wire-level field names in
    // user-visible text).
    if (sponsorId === null) {
      setStatus({ kind: "error", detail: "Sponsor is required." });
      return;
    }
    if (trimmedTitle === "") {
      setStatus({ kind: "error", detail: "Title is required." });
      return;
    }

    setStatus({ kind: "pending" });

    // Only a tag the operator picked an EXPLICIT voice for rides the plan — a tag left at "Station
    // default" is simply omitted (never a blank voiceId, which the server refuses outright:
    // AdsController.ValidateVoicePlanEntries) and falls back to the station voice at render time
    // (AdRenderService.ParseVoicePlan's own degrade). `flatMap` over a local, already-narrowed
    // `voiceId` (not `tags.filter(...).map(...)` re-reading the record and casting) — no `as
    // string` anywhere in this file.
    const voicePlan: AdVoicePlanEntry[] = tags.flatMap((tag) => {
      const voiceId = voicesByTag[tag];
      return voiceId !== undefined && voiceId !== "" ? [{ tag, voiceId, pace: 1.0 }] : [];
    });

    const body: AdSpotSaveBody = {
      sponsorId,
      title: trimmedTitle,
      brief: brief.trim() === "" ? null : brief.trim(),
      script: script.trim() === "" ? null : script,
      voicePlan: voicePlan.length > 0 ? voicePlan : null,
      spotSeconds,
      bedMediaId: bed?.mediaId ?? null,
    };
    const clear = clearedFields(initial, body);
    if (clear.length > 0) body.clear = clear;

    const outcome = await updateAdSpot(initial.id, initial.version, body);

    if (!outcome.ok) {
      setStatus({ kind: "error", detail: outcome.detail, field: outcome.field, ruleId: outcome.ruleId });
      return;
    }
    setStatus({ kind: "idle" });
    onSaved(outcome.spot);
  }

  return (
    <Dialog.Root
      open
      onOpenChange={(open) => {
        if (!open) onCancel();
      }}
    >
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40 transition-opacity duration-200 ease-out motion-reduce:transition-none" />
        <Dialog.Content
          className="fixed left-1/2 top-1/2 z-50 flex max-h-[85vh] w-[calc(100%-2rem)] max-w-lg -translate-x-1/2 -translate-y-1/2 flex-col overflow-y-auto rounded-[6px] border border-line bg-surface p-6 transition-opacity duration-200 ease-out focus:outline-none motion-reduce:transition-none"
          onCloseAutoFocus={restoreFocus.onCloseAutoFocus}
        >
          <Dialog.Title className="font-display text-[1.1rem] text-ink">Edit spot</Dialog.Title>

          {status.kind === "error" && status.field !== "script" && (
            <p role="alert" aria-live="assertive" className="mt-3 text-[0.82rem] text-danger">
              {status.detail}
              {status.ruleId !== undefined && ` (rule: ${status.ruleId})`}
            </p>
          )}

          <form
            onSubmit={(e) => {
              void handleSubmit(e);
            }}
            className="mt-4 flex flex-col gap-4"
          >
            <SponsorPicker id="ad-sponsor" value={sponsorId} sponsors={sponsors} disabled={isPending} onChange={setSponsorId} />

            <FieldRow label="Title" htmlFor="ad-title">
              <input
                id="ad-title"
                value={title}
                onChange={(e) => setTitle(e.currentTarget.value)}
                disabled={isPending}
                className={FIELD_INPUT_CLASSES}
              />
            </FieldRow>

            <FieldRow label="Angle" htmlFor="ad-brief">
              <textarea
                id="ad-brief"
                rows={2}
                value={brief}
                onChange={(e) => setBrief(e.currentTarget.value)}
                disabled={isPending}
                placeholder="What the script is about. A note for you, never read on air."
                className={`${FIELD_INPUT_CLASSES} resize-y py-2`}
              />
            </FieldRow>

            <FieldRow label="Script" htmlFor="ad-script">
              <textarea
                id="ad-script"
                rows={6}
                value={script}
                onChange={(e) => setScript(e.currentTarget.value)}
                disabled={isPending}
                placeholder={"ANNOUNCER: ..."}
                className={`${FIELD_INPUT_CLASSES} resize-y py-2 font-mono`}
              />
              {shortWarning !== null && (
                <p role="status" className="text-[0.78rem] text-caution">
                  {shortWarning}
                </p>
              )}
              {status.kind === "error" && status.field === "script" && (
                <p role="alert" aria-live="assertive" className="text-[0.78rem] text-danger">
                  {status.detail}
                  {status.ruleId !== undefined && ` (rule: ${status.ruleId})`}
                </p>
              )}
            </FieldRow>

            {tags.length > 0 && (
              <div className="flex flex-col gap-3">
                <p className={FIELD_LABEL_CLASSES}>Voice cast</p>
                {tags.map((tag) => (
                  <div key={tag} className="flex flex-col gap-1">
                    <span className="text-[0.78rem] font-semibold text-accent-2">{tag}</span>
                    <VoiceControl
                      id={`ad-voice-${tag}`}
                      value={voicesByTag[tag] ?? ""}
                      onChange={(voiceId) => handleVoiceChange(tag, voiceId)}
                      disabled={isPending}
                    />
                  </div>
                ))}
              </div>
            )}

            <FieldRow label="Length" htmlFor="ad-seconds">
              <select
                id="ad-seconds"
                value={spotSeconds}
                onChange={(e) => setSpotSeconds(Number(e.currentTarget.value))}
                disabled={isPending}
                className={`${FIELD_INPUT_CLASSES} w-fit`}
              >
                {SPOT_SECONDS_OPTIONS.map((seconds) => (
                  <option key={seconds} value={seconds}>
                    {seconds}s
                  </option>
                ))}
              </select>
            </FieldRow>

            <BedPicker
              selected={bed}
              onSelect={setBed}
              onClear={() => setBed(null)}
              disabled={isPending}
            />

            <div className="mt-2 flex justify-end gap-2">
              <Button type="button" variant="secondary" onClick={onCancel} disabled={isPending}>
                Cancel
              </Button>
              <Button type="submit" disabled={isPending}>
                {isPending ? "Saving…" : "Save"}
              </Button>
            </div>
          </form>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}

/** gh-#670 — every field that was set when the dialog opened and is empty in `body` now. A null in
 * `body` alone would read as "unchanged" server-side, so these ride the `clear` list. */
function clearedFields(initial: AdSpotDto, body: AdSpotSaveBody): AdSpotClearField[] {
  const clear: AdSpotClearField[] = [];
  if (initial.brief !== null && body.brief === null) clear.push("brief");
  if (initial.script !== null && body.script === null) clear.push("script");
  if ((initial.voicePlan?.length ?? 0) > 0 && body.voicePlan === null) clear.push("voicePlan");
  if (initial.bedMediaId !== null && body.bedMediaId === null) clear.push("bedMediaId");
  return clear;
}
