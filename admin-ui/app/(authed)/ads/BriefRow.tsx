"use client";

import { useId, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { Chip } from "@/components/ui/chip";
import { toast } from "@/components/ui/toast";
import { useConfirm } from "@/components/ui/confirm-dialog";
import {
  deleteAdBrief,
  setAdBriefEnabled,
  updateAdBrief,
  writeSpotFromBrief,
  type AdBriefDto,
  type AdBriefEditBody,
} from "@/lib/ads-api";
import { FieldRow, FIELD_INPUT_CLASSES, FIELD_LABEL_CLASSES } from "./FieldRow";

interface BriefRowProps {
  brief: AdBriefDto;
  /** Called after any successful write, so the page re-reads from the server. */
  onChanged: () => void;
  /** Pack rows only: copy this brief into the Add form as a new owner brief. */
  onDuplicate: (brief: AdBriefDto) => void;
}

type EditStatus = { kind: "idle" } | { kind: "pending" } | { kind: "error"; detail: string };

/**
 * One brief in the Briefs list (gh-#704). The row opens to show the premise, tone and structure.
 * An owner brief can be edited or deleted. A pack brief is read-only, because reinstalling the pack
 * refreshes it in place, so it offers Duplicate instead. Every write ends in `onChanged()`.
 */
export function BriefRow({ brief, onChanged, onDuplicate }: BriefRowProps): ReactNode {
  const confirm = useConfirm();
  const detailsId = useId();
  const isPack = brief.packSlug !== null;

  const [open, setOpen] = useState(false);
  const [editing, setEditing] = useState(false);
  const [premise, setPremise] = useState(brief.premise ?? "");
  const [tone, setTone] = useState(brief.tone ?? "");
  const [structure, setStructure] = useState(brief.structure ?? "");
  const [status, setStatus] = useState<EditStatus>({ kind: "idle" });
  const [togglePending, setTogglePending] = useState(false);
  const [deletePending, setDeletePending] = useState(false);
  const [writePending, setWritePending] = useState(false);

  const isPending = status.kind === "pending";

  async function handleToggle(): Promise<void> {
    setTogglePending(true);
    const outcome = await setAdBriefEnabled(brief.id, !brief.enabled);
    setTogglePending(false);
    if (!outcome.ok) {
      toast.error(outcome.detail);
      return;
    }
    onChanged();
  }

  /** gh-#690: a new draft from this brief; the station writes its script in the background. */
  async function handleWriteSpot(): Promise<void> {
    setWritePending(true);
    const outcome = await writeSpotFromBrief(brief.id);
    setWritePending(false);
    if (!outcome.ok) {
      toast.error(outcome.detail);
      return;
    }
    toast.success(`Writing a spot for ${brief.sponsor.name}. It shows up in the Draft tab when it's done.`);
  }

  function startEdit(): void {
    setPremise(brief.premise ?? "");
    setTone(brief.tone ?? "");
    setStructure(brief.structure ?? "");
    setStatus({ kind: "idle" });
    setEditing(true);
  }

  async function handleSave(e: FormEvent<HTMLFormElement>): Promise<void> {
    e.preventDefault();
    const body = buildBriefEdit(brief, premise, tone, structure);
    if (body === "premise-blank") {
      setStatus({ kind: "error", detail: "The premise can't be empty." });
      return;
    }
    if (body === null) {
      setStatus({ kind: "idle" });
      setEditing(false);
      return;
    }
    setStatus({ kind: "pending" });
    const outcome = await updateAdBrief(brief.id, body);
    if (!outcome.ok) {
      setStatus({ kind: "error", detail: outcome.detail });
      return;
    }
    setStatus({ kind: "idle" });
    setEditing(false);
    toast.success("Brief saved.");
    onChanged();
  }

  async function handleDelete(): Promise<void> {
    const confirmed = await confirm({
      title: "Delete this brief?",
      consequence: `The brief for ${brief.sponsor.name} goes away for good. Spots already written from it keep their own copy.`,
      confirmLabel: "Delete brief",
      destructive: true,
    });
    if (!confirmed) return;
    setDeletePending(true);
    const outcome = await deleteAdBrief(brief.id);
    setDeletePending(false);
    if (!outcome.ok) {
      toast.error(outcome.detail);
      return;
    }
    toast.success("Brief deleted.");
    onChanged();
  }

  return (
    <div className="py-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-center gap-2">
            <p className="truncate text-[0.9rem] text-ink">{brief.sponsor.name}</p>
            <Chip title={brief.packSlug ?? undefined}>{isPack ? `Pack: ${brief.packSlug}` : "Owner"}</Chip>
          </div>
          {brief.premise !== null && !open && <p className="truncate text-[0.8rem] text-mute">{brief.premise}</p>}
        </div>

        <div className="flex items-center gap-3">
          <Button
            type="button"
            variant="secondary"
            aria-label={`Write a spot: ${brief.sponsor.name}`}
            disabled={writePending}
            onClick={() => {
              void handleWriteSpot();
            }}
          >
            {writePending ? "Writing…" : "Write a spot"}
          </Button>
          <Button
            type="button"
            variant="secondary"
            aria-expanded={open}
            aria-controls={detailsId}
            onClick={() => {
              setOpen((was) => !was);
              setEditing(false);
            }}
          >
            {open ? "Hide" : "Details"}
          </Button>
          <label className="flex min-h-10 items-center gap-1.5 text-[0.85rem] text-ink">
            <input
              type="checkbox"
              checked={brief.enabled}
              aria-label={`Enabled: ${brief.sponsor.name}`}
              disabled={togglePending}
              onChange={() => {
                void handleToggle();
              }}
            />
            Enabled
          </label>
        </div>
      </div>

      {open && (
        <div id={detailsId} className="mt-3 rounded-[6px] border border-line bg-surface-2 p-4">
          {editing ? (
            <form
              aria-label={`Edit brief for ${brief.sponsor.name}`}
              onSubmit={(e) => {
                void handleSave(e);
              }}
              className="flex flex-col gap-3"
            >
              {status.kind === "error" && (
                <p role="alert" aria-live="assertive" className="text-[0.82rem] text-danger">
                  {status.detail}
                </p>
              )}
              <FieldRow label="Premise" htmlFor={`brief-${brief.id}-premise`}>
                <textarea
                  id={`brief-${brief.id}-premise`}
                  rows={2}
                  value={premise}
                  onChange={(e) => setPremise(e.currentTarget.value)}
                  disabled={isPending}
                  className={`${FIELD_INPUT_CLASSES} resize-y py-2`}
                />
              </FieldRow>
              <FieldRow label="Tone" htmlFor={`brief-${brief.id}-tone`}>
                <input
                  id={`brief-${brief.id}-tone`}
                  value={tone}
                  onChange={(e) => setTone(e.currentTarget.value)}
                  disabled={isPending}
                  className={FIELD_INPUT_CLASSES}
                />
              </FieldRow>
              <FieldRow label="Structure" htmlFor={`brief-${brief.id}-structure`}>
                <textarea
                  id={`brief-${brief.id}-structure`}
                  rows={2}
                  value={structure}
                  onChange={(e) => setStructure(e.currentTarget.value)}
                  disabled={isPending}
                  className={`${FIELD_INPUT_CLASSES} resize-y py-2`}
                />
              </FieldRow>
              <div className="flex gap-2">
                <Button type="submit" disabled={isPending}>
                  {isPending ? "Saving…" : "Save"}
                </Button>
                <Button type="button" variant="secondary" onClick={() => setEditing(false)} disabled={isPending}>
                  Cancel
                </Button>
              </div>
            </form>
          ) : (
            <div className="flex flex-col gap-3">
              <dl className="flex flex-col gap-2 text-[0.85rem]">
                <BriefField label="Premise" value={brief.premise} />
                <BriefField label="Tone" value={brief.tone} />
                <BriefField label="Structure" value={brief.structure} />
              </dl>
              {isPack ? (
                <div className="flex flex-wrap items-center gap-3">
                  <Button type="button" variant="secondary" onClick={() => onDuplicate(brief)}>
                    Duplicate
                  </Button>
                  <p className="text-[0.78rem] text-mute">
                    Briefs from an ad pack can&apos;t be changed. Duplicate it to make your own copy.
                  </p>
                </div>
              ) : (
                <div className="flex gap-2">
                  <Button type="button" variant="secondary" onClick={startEdit}>
                    Edit
                  </Button>
                  <Button
                    type="button"
                    variant="secondary"
                    disabled={deletePending}
                    onClick={() => {
                      void handleDelete();
                    }}
                  >
                    Delete
                  </Button>
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </div>
  );
}

function BriefField({ label, value }: { label: string; value: string | null }): ReactNode {
  return (
    <div>
      <dt className={FIELD_LABEL_CLASSES}>{label}</dt>
      <dd className="whitespace-pre-wrap text-ink">{value ?? <span className="text-mute">Not set</span>}</dd>
    </div>
  );
}

/** gh-#704 — the sparse PATCH body for an edit: only the fields that changed, with a blanked hint named in
 * `clear` (the gh-#670 rule). `null` when nothing changed; `"premise-blank"` when the premise was emptied. */
function buildBriefEdit(
  brief: AdBriefDto,
  premise: string,
  tone: string,
  structure: string
): AdBriefEditBody | "premise-blank" | null {
  const body: AdBriefEditBody = {};
  const clear: ("tone" | "structure")[] = [];

  const newPremise = premise.trim();
  if (newPremise === "") return "premise-blank";
  if (newPremise !== (brief.premise ?? "").trim()) body.premise = newPremise;

  for (const [field, value, original] of [
    ["tone", tone, brief.tone],
    ["structure", structure, brief.structure],
  ] as const) {
    const next = value.trim();
    if (next === (original ?? "").trim()) continue;
    if (next === "") clear.push(field);
    else body[field] = next;
  }

  if (clear.length > 0) body.clear = clear;
  return Object.keys(body).length === 0 ? null : body;
}
