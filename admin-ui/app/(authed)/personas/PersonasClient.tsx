"use client";

import { Fragment, useRef, useState, type FormEvent, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { Chip } from "@/components/ui/chip";
import { EmptyState } from "@/components/ui/empty-state";
import { toast } from "@/components/ui/toast";
import { formatDateStamp } from "@/lib/format-clock";
import { readErrorMessage } from "@/lib/problem-details";
import { EngineVoicePickers } from "@/components/EngineVoicePickers";
import {
  KOKORO_ENGINE,
  personaVoiceMap,
  type EngineVoiceMap,
} from "@/lib/engine-voice-map";
import { useVoiceEngines } from "@/lib/use-voice-engines";
import { useVoiceList } from "@/lib/use-voice-list";
import { VoiceControl } from "../safe-content/VoiceControl";
import { AUTOMATIC_COLOR, colorRequestFields, DjColorPicker } from "../_components/DjColorPicker";
import { DjColorSwatch } from "../_components/DjColorSwatch";
import { BulkApplySuggestedModal } from "./BulkApplySuggestedModal";
import { DraftThinLoreButton } from "./DraftThinLoreButton";
import { FireModal } from "./FireModal";
import { PersonaAvatarPackPicker } from "./PersonaAvatarPackPicker";
import { PersonaExportLink } from "./PersonaExportLink";
import { PersonaFace } from "./PersonaFace";
import { PersonaFaceEditor } from "./PersonaFaceEditor";
import { PersonaImportPanel } from "./PersonaImportPanel";
import { PersonaPreview } from "./PersonaPreview";
import { PersonaMemorySection } from "./PersonaMemorySection";
import { PersonaPromptSection } from "./PersonaPromptSection";
import { PersonaTasteSection } from "./PersonaTasteSection";
import { usePersonaVoiceWarning } from "./use-persona-voice-warning";
import type { PersonaDto } from "./types";

export interface PersonasClientProps {
  /** Every persona row, from GET /api/personas (SPEC F35.4). */
  initialPersonas: PersonaDto[];
  /** Ids of every persona appearing in ≥1 `GET /api/schedule` segment (SPEC F94.1, STORY-246,
   * PLAN T127) — drives the Scheduled/Bench split. Optional, defaulting to none scheduled: a
   * schedule-less render (a failed read, or the pre-clock all-music week, F91.4) is always legal,
   * mirroring `page.tsx`'s own degrade posture. */
  scheduledPersonaIds?: readonly number[];
  /** The persona currently on the air, by NAME (SPEC F91.5) — resolved server-side via
   * `GET /api/status`'s resolver-sourced `llm.activePersona`. Matched against a row's own `name`
   * rather than an id: `/api/status` carries no persona id, and `station.persona.name` is
   * database-unique (`db/09-persona-migration.sh`), so a name match is exact, not a fuzzy guess.
   * `null` when no persona is on the air right now, or the status read failed. */
  onAirPersonaName?: string | null;
  /** Test-only injection point for the provenance badge's `formatDateStamp` call; production omits
   * this and gets the browser's local zone — the same StatusTiles/BoothLogFeed/LlmCallsFeed
   * idiom, not a bespoke one. */
  timeZone?: string;
  /** True only when `Memory:LifeExtraction:Enabled` is known to be false (page-derived); drives the
   * Life tab's empty text. Defaults false: unknown is never claimed as off. */
  lifeExtractionOff?: boolean;
}

/** Shape of a `PersonaRequest` body accepted by POST/PATCH /api/personas (SPEC F35.4). `soul`
 * (gh-#256) is only ever sent when editing a card-narrative persona — see `requestBodyFrom`. */
interface PersonaRequestBody {
  name: string;
  backstory: string;
  style: string;
  voice?: string;
  /** Voice per engine, only sent while the per-engine pickers are showing (SPEC F219.10). */
  voices?: Record<string, string>;
  soul?: string;
  /** A chosen palette token (gh-#261); absent = unchanged. */
  color?: string;
  /** `["color"]` when Automatic replaced a stored colour; absent = nothing to clear. */
  clear?: string[];
}

/** `edit` carries the card facts frozen at `startEdit` time (gh-#256): whether this persona's
 * narrative lives in its F71.1 card (`cardNarrative` — the catalog-hire shape: blank legacy
 * backstory/style, non-empty soul), plus the read-only quirks/lore the form displays. Frozen here
 * rather than re-derived per render so a background list refresh can't flip the form's shape mid
 * edit. */
type FormMode =
  | { kind: "create" }
  | { kind: "edit"; id: number; cardNarrative: boolean; quirks: string[]; lore: string[] };

interface FormValues {
  name: string;
  backstory: string;
  style: string;
  voice: string;
  /** The voice per engine (SPEC F219.10), edited by the per-engine pickers; `voice` is its own-engine entry. */
  voices: EngineVoiceMap;
  /** The engine `voice` belongs to — the card's own, Kokoro for a new DJ. */
  ownEngine: string;
  /** The card's soul text, verbatim (gh-#256) — only the card-narrative edit form binds it. */
  soul: string;
  /** The picked DJ colour token; "" is Automatic (gh-#261). */
  color: string;
  /** The colour stored when the edit began, so an untouched picker sends nothing. "" when none. */
  storedColor: string;
}

const EMPTY_FORM: FormValues = {
  name: "",
  backstory: "",
  style: "",
  voice: "",
  voices: {},
  ownEngine: KOKORO_ENGINE,
  soul: "",
  color: AUTOMATIC_COLOR,
  storedColor: AUTOMATIC_COLOR,
};

const STYLE_SUMMARY_MAX = 60;

/** True when this persona's narrative lives in its card, not the legacy columns (gh-#256) — the
 * shape every catalog hire produces (`PersonaImportRepository` blanks backstory/style on purpose).
 * An authored persona always carries its narrative in the legacy columns, so it never matches. */
function isCardNarrative(persona: PersonaDto): boolean {
  return persona.backstory.trim() === "" && persona.style.trim() === "" && persona.soul.trim() !== "";
}

/** The `Style:` line embedded in a card soul (gh-#256) — catalog cards fold style into the soul
 * text rather than the legacy column, so the roster's Style column parses it back out for display.
 * Display-only: nothing ever writes this parse back anywhere. */
function styleFromSoul(soul: string): string {
  const match = /^Style:\s*(.+)$/m.exec(soul);
  return match?.[1]?.trim() ?? "";
}

/** Truncates the style field for the list column — "" reads as "No style set" rather than a
 * blank cell, so an unstyled persona doesn't look like a loading glitch. */
function summarizeStyle(style: string): string {
  const trimmed = style.trim();
  if (trimmed === "") return "No style set";
  return trimmed.length > STYLE_SUMMARY_MAX ? `${trimmed.slice(0, STYLE_SUMMARY_MAX - 1)}…` : trimmed;
}

/** `""` is the station-default sentinel (SPEC F35.1) — shown as "Station default" everywhere a
 * persona's voice is displayed, matching the VoiceControl's own first option. */
function displayVoice(voice: string): string {
  return voice.trim() === "" ? "Station default" : voice;
}

/** Provenance badge (SPEC F90.7/F94.4, T105/T130): "Hired · &lt;source&gt; · &lt;date&gt;" for an
 * imported persona, nothing for one authored in place. Reads "Hired" for EVERY provenance — a
 * file upload's `importedFrom: "file"` row included — SPEC F94.4 draws no split here: the file
 * path keeps "Import" for its own ACTION copy (the button/modal/success text over on
 * `PersonaImportPanel`), but this one shared badge component speaks a single wording regardless of
 * origin. `importedFrom` renders VERBATIM — `"file"` or a raw catalog slug — this is provenance,
 * not decoration, so it is never prettified (ruled). The date uses `formatDateStamp` —
 * `lib/format-clock.ts`'s bare-calendar-date formatter — NOT `formatUpSince` (that one folds its
 * own `HH:MM · Mon D` pair, no year, into the string, which would both break the badge's literal
 * three-field shape and silently collide two imports a year apart). `timeZone` is a plain
 * pass-through from the page prop, the house test-injection idiom.
 *
 * The shared `Chip` component (`components/ui/chip.tsx`, gh-#375 extraction — adjudicated
 * compatible: this badge's own className differed from the other four sites only by `ml-2` in
 * place of `w-fit`, and `inline-flex` already sizes to its content with no explicit width utility
 * either way, so adding `Chip`'s own `w-fit` here changes nothing rendered) with an `ml-2` override
 * — this badge sits inline immediately after the persona's name text (unlike every other chip
 * site's standalone placement), so it alone needs the extra left margin. */
function ProvenanceBadge({
  importedFrom,
  importedAt,
  timeZone,
}: {
  importedFrom: string;
  importedAt: string;
  timeZone?: string;
}): ReactNode {
  return <Chip className="ml-2">{`Hired · ${importedFrom} · ${formatDateStamp(importedAt, { timeZone })}`}</Chip>;
}

/** On The Air badge (SPEC F94.1, STORY-246, PLAN T127) — the roster's replacement for the retired
 * activate/deactivate switch: shown on whichever persona is currently on the air (see
 * `PersonasClientProps.onAirPersonaName`'s own remarks for the name-match rationale). Rust/
 * `--accent` pill — the Wireless "ON AIR" token (design-aesthetic skill) — deliberately the SAME
 * treatment the retired "Active" badge used, just renamed and re-sourced, and visually distinct
 * from `ProvenanceBadge`'s quiet bordered-chip right next to it. No pulsing dot: that animation is
 * reserved for the now-playing hero card, the only ambient motion this UI permits anywhere. */
function OnAirBadge(): ReactNode {
  return (
    <span className="ml-2 inline-flex items-center rounded-[999px] bg-accent px-2 py-0.5 text-[0.68rem] font-semibold uppercase tracking-[0.12em] text-accent-ink">
      On the air
    </span>
  );
}

/** gh-#256: a card-narrative edit submits the soul VERBATIM and leaves backstory/style at the
 * blank values the hire flow stored — never copies soul text into the legacy fields, which would
 * relabel it through the server's legacy soul rebuild and break the round trip. */
function requestBodyFrom(form: FormValues, cardNarrative: boolean, engineNames: readonly string[] | null): PersonaRequestBody {
  const body: PersonaRequestBody = {
    name: form.name.trim(),
    backstory: form.backstory,
    style: form.style,
  };
  if (form.voice.trim() !== "") body.voice = form.voice;
  // Lockstep (server, PersonaCard.WithVoice): `voice` is the voice of the card's own engine (`form.ownEngine`, from
  // the server's `voiceEngine`) and wins over a disagreeing entry, so the picker edits keep it equal to that entry.
  // Every registry engine is sent; a blank id clears that engine's voice.
  if (engineNames !== null) {
    body.voices = Object.fromEntries(engineNames.map((name) => [name, form.voices[name] ?? ""]));
  }
  if (cardNarrative) body.soul = form.soul;
  Object.assign(body, colorRequestFields(form.color, form.storedColor));
  return body;
}

const FIELD_LABEL_CLASSES = "text-[0.82rem] font-semibold text-mute";
const FIELD_INPUT_CLASSES =
  "h-9 rounded-[6px] border border-line bg-surface px-2 text-[0.85rem] text-ink disabled:opacity-50";
const HEADER_CELL = "py-2 pr-3 text-[0.68rem] font-semibold uppercase tracking-[0.12em] text-accent-2";

/**
 * The Personas page's client half (SPEC F35.7, STORY-126): list/create/edit/delete over
 * `/api/personas`, and a preview action (`PersonaPreview`) both per row and for the form's
 * in-progress draft. Personas carry no `If-Match` (F35.4's documented single-writer deviation —
 * see `PersonaController`), so writes here go straight through `fetch` rather than the ETag-bearing
 * `useRowPatch` hook; failures toast per F31.3, mirroring SafeContentClient/LibrariesTab's
 * detail-first ProblemDetails reader.
 *
 * PLAN T68 (STORY-209/210, SPEC F79) adds three more surfaces: `PersonaExportLink` per row
 * (a plain download anchor, F79.1); `PersonaImportPanel` (file → preview → confirm → import,
 * F79.4–F79.6) whose success refreshes this list via `refreshPersonas` rather than splicing a
 * partial row in (the import response carries no full `PersonaDto`); and the F79.4/F79.5
 * import-warning banner in the edit form, derived on read by `usePersonaVoiceWarning` and linked
 * to the `VoiceControl` picker right below it.
 *
 * PLAN T78 (STORY-219, SPEC F86.7) adds a per-row "Taste" disclosure toggle (mirrors
 * LlmCallsFeed's own expanded-detail-row idiom: a `Set` of expanded ids, an extra full-width `<tr>`
 * beneath the toggled row). `PersonaTasteSection` owns the lazy fetch itself — mounting it only
 * once a row is expanded is what keeps `GET /api/personas/{id}/taste` from firing for every row on
 * page load.
 *
 * PLAN T105 (STORY-237, SPEC F90.7) adds the `ProvenanceBadge` next to the name for a persona
 * imported by either path (catalog or file, F90.5/F90.6) — nothing renders for one authored in
 * place. The badge reads straight off the row's own `importedFrom`/`importedAt`; re-import (same
 * `PersonaImportPanel` → `refreshPersonas` round trip T68 already wired) simply refreshes the list,
 * which re-derives the badge with no bespoke handling here.
 *
 * PLAN T127 (STORY-246, SPEC F94.1) replaces the switch with the roster: the flat persona table
 * splits into Scheduled/Bench sections (`scheduledPersonaIds`, derived server-side from
 * `GET /api/schedule`) and an `OnAirBadge` replaces the retired "Active" pill (`onAirPersonaName`,
 * resolved server-side from `GET /api/status`'s schedule-backed resolver — see that prop's own
 * remarks for the name-match rationale). There is no more client-side "active" state at all: the
 * retired `Station:Persona:ActiveId` write (and the Activate/Deactivate button that made it) is
 * gone outright, not merely hidden — the format clock is now the only thing that decides who's on
 * the air.
 *
 * PLAN T128 (STORY-247, SPEC F94.2) makes Fire a BENCH-ONLY affordance: a Scheduled row renders no
 * delete/fire control at all (F91.9's FK guard already 409s that delete server-side, so the UI
 * doesn't offer a button that always fails — unpainting a scheduled DJ is T129's schedule editor,
 * not a delete). A Bench row's former generic-confirm "Delete" button becomes "Fire", which opens
 * `FireModal` — an export-first confirm — instead of `useConfirm()`; `handleFireConfirm` below is
 * the same fetch/toast/list-splice shape `handleSubmit`'s own mutations already use, just renamed
 * and freed of the confirm-dialog step the modal now owns itself. The RACE case (a slot painted
 * onto this persona between this render and the click) answers with the same 409 `detail` the
 * PLAN T127 Delete button already surfaced honestly — `handleFireConfirm` closes the modal on
 * EITHER outcome (success or 409) so the toast is what the operator sees next, not a stale dialog.
 */
export function PersonasClient({
  initialPersonas,
  scheduledPersonaIds = [],
  onAirPersonaName = null,
  timeZone,
  lifeExtractionOff = false,
}: PersonasClientProps): ReactNode {
  const [personas, setPersonas] = useState<PersonaDto[]>(initialPersonas);

  const [mode, setMode] = useState<FormMode>({ kind: "create" });
  const [form, setForm] = useState<FormValues>(EMPTY_FORM);
  const [isSaving, setIsSaving] = useState(false);
  const nameFieldRef = useRef<HTMLInputElement | null>(null);

  // Fire (SPEC F94.2, STORY-247, PLAN T128) — `firingPersona` is which bench row's `FireModal` is
  // open (null = none), `isFiring` gates the modal's own Cancel/Delete buttons while the DELETE
  // request from `handleFireConfirm` is in flight.
  const [firingPersona, setFiringPersona] = useState<PersonaDto | null>(null);
  const [isFiring, setIsFiring] = useState(false);
  const [expandedTasteIds, setExpandedTasteIds] = useState<ReadonlySet<number>>(new Set());
  const [expandedMemoryIds, setExpandedMemoryIds] = useState<ReadonlySet<number>>(new Set());
  const [expandedPromptIds, setExpandedPromptIds] = useState<ReadonlySet<number>>(new Set());

  // Worn faces (SPEC F128.5/.6/.9, STORY-333, PLAN T296) — a per-persona cache-bust counter
  // (`PersonaFace`'s own remarks: 0 means "no write yet this session", so the first render never
  // appends a query param). Bumped by `PersonaFaceEditor`/`PersonaAvatarPackPicker`/
  // `BulkApplySuggestedModal` after any successful write to that persona's face; read by BOTH the
  // roster row's own thumbnail and the edit form's own portrait, so a write in either place
  // refreshes both together.
  const [avatarVersion, setAvatarVersion] = useState<ReadonlyMap<number, number>>(new Map());
  const [showBulkApplyModal, setShowBulkApplyModal] = useState(false);
  // Per DJ, bumped after "Draft lore for thin DJs" stores drafts for that DJ, so only its open Memory
  // section remounts and re-reads its list (the drafts then show on its Lore tab).
  const [memoryRefresh, setMemoryRefresh] = useState<ReadonlyMap<number, number>>(new Map());
  // Bumped when a Memory section changes a DJ's notes, so the thin-lore button re-reads its counts.
  const [loreCountsKey, setLoreCountsKey] = useState(0);

  function refreshMemorySections(personaIds: readonly number[]): void {
    setMemoryRefresh((prev) => {
      const next = new Map(prev);
      for (const id of personaIds) next.set(id, (next.get(id) ?? 0) + 1);
      return next;
    });
  }

  function bumpAvatarVersion(personaId: number): void {
    setAvatarVersion((prev) => {
      const next = new Map(prev);
      next.set(personaId, (next.get(personaId) ?? 0) + 1);
      return next;
    });
  }

  // Scheduled/Bench split (SPEC F94.1, STORY-246) — a Set for O(1) membership, built fresh each
  // render off the prop rather than mirrored into state: there is nothing here for this component
  // to own or mutate locally, unlike `personas` itself (create/edit/delete all splice that array).
  const scheduledIds = new Set(scheduledPersonaIds);
  const scheduledPersonas = personas.filter((p) => scheduledIds.has(p.id));
  const benchPersonas = personas.filter((p) => !scheduledIds.has(p.id));

  // F79.4/F79.5 import-warning derivation: the live voice list (shared implementation with
  // VoiceControl's own dropdown, see useVoiceList's remarks) compared against the edit-form
  // candidate's export card. null candidate outside the edit form clears any prior warning.
  const voiceList = useVoiceList();
  // F219.10: one picker per engine once the engine list is known; until then (or if it fails) the single picker.
  const voiceEngines = useVoiceEngines();
  const editingPersona = mode.kind === "edit" ? personas.find((p) => p.id === mode.id) ?? null : null;
  const voiceWarning = usePersonaVoiceWarning(editingPersona, voiceList);

  const isNameBlank = form.name.trim() === "";

  /** Re-reads the full persona list (SPEC F79.3's import upsert may create or update a row this
   * component has no local copy of yet) — called after a successful import; best-effort, since
   * the import itself already succeeded and toasted (F28.9). */
  async function refreshPersonas(): Promise<void> {
    try {
      const resp = await fetch("/api/personas");
      if (resp.ok) {
        setPersonas((await resp.json()) as PersonaDto[]);
      }
    } catch {
      // stale list until the next action — not a lost write.
    }
  }

  /** Toggles the Prompt disclosure for one persona row (gh-#273) — same shape as the Taste toggle. */
  function togglePrompt(id: number): void {
    setExpandedPromptIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  /** Toggles the Memory disclosure for one persona row (SPEC F218.25) — same shape as the Taste toggle. */
  function toggleMemory(id: number): void {
    setExpandedMemoryIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  /** Toggles the Taste disclosure for one persona row (SPEC F86.7) — mirrors LlmCallsFeed's own
   * expanded-id-set toggle. Collapsing simply unmounts `PersonaTasteSection`; re-expanding fetches
   * again rather than caching a stale read, matching this section's read-only-inspector posture. */
  function toggleTaste(id: number): void {
    setExpandedTasteIds((prev) => {
      const next = new Set(prev);
      if (next.has(id)) {
        next.delete(id);
      } else {
        next.add(id);
      }
      return next;
    });
  }

  function startEdit(persona: PersonaDto): void {
    setMode({
      kind: "edit",
      id: persona.id,
      cardNarrative: isCardNarrative(persona),
      quirks: persona.quirks,
      lore: persona.lore,
    });
    setForm({
      name: persona.name,
      backstory: persona.backstory,
      style: persona.style,
      voice: persona.voice,
      voices: personaVoiceMap(persona.voice, persona.voiceEngine ?? KOKORO_ENGINE, persona.voices),
      ownEngine: persona.voiceEngine ?? KOKORO_ENGINE,
      soul: persona.soul,
      color: persona.color ?? AUTOMATIC_COLOR,
      storedColor: persona.color ?? AUTOMATIC_COLOR,
    });
  }

  function cancelEdit(): void {
    setMode({ kind: "create" });
    setForm(EMPTY_FORM);
  }

  function focusNameField(): void {
    nameFieldRef.current?.focus();
  }

  async function handleSubmit(e: FormEvent<HTMLFormElement>): Promise<void> {
    e.preventDefault();
    if (isNameBlank) return;

    setIsSaving(true);
    const body = requestBodyFrom(form, mode.kind === "edit" && mode.cardNarrative, voiceEngines.kind === "loaded" ? voiceEngines.data.engines.map((e) => e.name) : null);

    try {
      const resp =
        mode.kind === "create"
          ? await fetch("/api/personas", {
              method: "POST",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify(body),
            })
          : await fetch(`/api/personas/${mode.id}`, {
              method: "PATCH",
              headers: { "Content-Type": "application/json" },
              body: JSON.stringify(body),
            });

      if (resp.status === 201 || resp.status === 200) {
        const saved = (await resp.json()) as PersonaDto;
        setPersonas((prev) => {
          const next =
            mode.kind === "create"
              ? [...prev, saved]
              : prev.map((p) => (p.id === saved.id ? saved : p));
          return [...next].sort((a, b) => a.name.localeCompare(b.name));
        });
        toast.success(mode.kind === "create" ? `"${saved.name}" created.` : `"${saved.name}" updated.`);
        setMode({ kind: "create" });
        setForm(EMPTY_FORM);
        setIsSaving(false);
        return;
      }

      toast.error(await readErrorMessage(resp));
    } catch {
      toast.error("Network error — check your connection");
    }
    setIsSaving(false);
  }

  /** Fires (deletes) the persona `FireModal` is currently open for — called once its own
   * export-first gate is satisfied (SPEC F94.2, STORY-247 AC2/AC4, PLAN T128). A 409 here means the
   * format-clock schedule picked up a slot naming this persona between this render and the click
   * (the RACE case, STORY-247 AC-race) — the store's own FK guard (F91.9) rejects the delete, and
   * this closes the modal on EITHER outcome so the toast (success or the server's own slot-naming
   * `detail`, via `readErrorMessage`) is what the operator sees next, not a stale dialog sitting on
   * top of it. The close itself is scoped to THIS persona's id (F4 fix) — a slow DELETE response
   * landing after the operator has already cancelled and reopened `FireModal` for a different bench
   * row must not blow away that unrelated modal's own state. */
  async function handleFireConfirm(): Promise<void> {
    const persona = firingPersona;
    if (persona === null) return;

    setIsFiring(true);
    try {
      const resp = await fetch(`/api/personas/${persona.id}`, { method: "DELETE" });
      if (resp.status === 204) {
        setPersonas((prev) => prev.filter((p) => p.id !== persona.id));
        if (mode.kind === "edit" && mode.id === persona.id) cancelEdit();
        toast.success(`"${persona.name}" fired.`);
      } else {
        toast.error(await readErrorMessage(resp));
      }
    } catch {
      toast.error("Network error — check your connection");
    }
    setIsFiring(false);
    setFiringPersona((cur) => (cur?.id === persona.id ? null : cur));
  }

  const isSectionEditing = mode.kind === "edit";

  /** One roster row — shared by both the Scheduled and Bench tables (SPEC F94.1, STORY-246) so
   * neither section duplicates the other's markup. `onAirPersonaName` name-match is documented on
   * `PersonasClientProps` itself, not repeated per row. `section` (PLAN T128, SPEC F94.2) is the
   * ONLY thing that differs between the two: a Scheduled row renders no delete/fire control at
   * all, a Bench row gets "Fire" (opens `FireModal`) — see this component's own class doc for why
   * a Scheduled row never gets a button that would just 409. */
  function renderPersonaRow(persona: PersonaDto, section: "scheduled" | "bench"): ReactNode {
    const isOnAir = onAirPersonaName !== null && persona.name === onAirPersonaName;
    const isTasteExpanded = expandedTasteIds.has(persona.id);
    const isMemoryExpanded = expandedMemoryIds.has(persona.id);
    const isPromptExpanded = expandedPromptIds.has(persona.id);
    return (
      <Fragment key={persona.id}>
        <tr className="border-b border-line last:border-b-0">
          <td className="py-2 pr-3 text-ink">
            <span className="inline-flex items-center gap-2 align-middle">
              <DjColorSwatch color={persona.displayColor} testId={`persona-colour-${persona.name}`} />
              <PersonaFace
                personaId={persona.id}
                personaName={persona.name}
                version={avatarVersion.get(persona.id) ?? 0}
              />
              <span data-testid={`persona-name-${persona.name}`}>{persona.name}</span>
            </span>
            {isOnAir && <OnAirBadge />}
            {persona.importedFrom !== null && persona.importedAt !== null && (
              <ProvenanceBadge
                importedFrom={persona.importedFrom}
                importedAt={persona.importedAt}
                timeZone={timeZone}
              />
            )}
          </td>
          {/* gh-#256: a catalog-hired persona's style lives as a "Style:" line inside its card
              soul — parse it out for the column instead of showing "No style set" on every hire. */}
          <td className="py-2 pr-3 text-mute">
            {summarizeStyle(persona.style.trim() !== "" ? persona.style : styleFromSoul(persona.soul))}
          </td>
          <td className="py-2 pr-3 text-mute">{displayVoice(persona.voice)}</td>
          <td className="py-2 pr-3">
            <div className="flex flex-col gap-2">
              <div className="flex flex-wrap gap-2">
                <Button
                  type="button"
                  variant="secondary"
                  aria-label={`Edit ${persona.name}`}
                  onClick={() => startEdit(persona)}
                >
                  Edit
                </Button>
                {section === "bench" && (
                  <Button
                    type="button"
                    variant="secondary"
                    aria-label={`Fire ${persona.name}`}
                    onClick={() => setFiringPersona(persona)}
                  >
                    Fire
                  </Button>
                )}
                <PersonaExportLink persona={persona} />
                <Button
                  type="button"
                  variant="secondary"
                  aria-expanded={isTasteExpanded}
                  aria-label={`${isTasteExpanded ? "Hide" : "Show"} taste for ${persona.name}`}
                  onClick={() => toggleTaste(persona.id)}
                >
                  {isTasteExpanded ? "Hide taste" : "Taste"}
                </Button>
                <Button
                  type="button"
                  variant="secondary"
                  aria-expanded={isMemoryExpanded}
                  aria-label={`${isMemoryExpanded ? "Hide" : "Show"} memory for ${persona.name}`}
                  onClick={() => toggleMemory(persona.id)}
                >
                  {isMemoryExpanded ? "Hide memory" : "Memory"}
                </Button>
                <Button
                  type="button"
                  variant="secondary"
                  aria-expanded={isPromptExpanded}
                  aria-label={`${isPromptExpanded ? "Hide" : "Show"} prompt for ${persona.name}`}
                  onClick={() => togglePrompt(persona.id)}
                >
                  {isPromptExpanded ? "Hide prompt" : "Prompt"}
                </Button>
              </div>
              <PersonaPreview target={{ kind: "saved", personaId: persona.id, voice: persona.voice }} />
            </div>
          </td>
        </tr>
        {isTasteExpanded && (
          <tr className="border-b border-line last:border-b-0">
            <td colSpan={4} className="py-3">
              <div className="rounded-[6px] border border-line bg-surface-2 p-3">
                <PersonaTasteSection personaId={persona.id} personaName={persona.name} />
              </div>
            </td>
          </tr>
        )}
        {isMemoryExpanded && (
          <tr className="border-b border-line last:border-b-0">
            <td colSpan={4} className="py-3">
              <div className="rounded-[6px] border border-line bg-surface-2 p-3">
                <PersonaMemorySection
                  key={memoryRefresh.get(persona.id) ?? 0}
                  personaId={persona.id}
                  personaName={persona.name}
                  lifeExtractionOff={lifeExtractionOff}
                  onChanged={() => setLoreCountsKey((n) => n + 1)}
                />
              </div>
            </td>
          </tr>
        )}
        {isPromptExpanded && (
          <tr className="border-b border-line last:border-b-0">
            <td colSpan={4} className="py-3">
              <div className="rounded-[6px] border border-line bg-surface-2 p-3">
                <PersonaPromptSection personaId={persona.id} personaName={persona.name} />
              </div>
            </td>
          </tr>
        )}
      </Fragment>
    );
  }

  /** One roster section's table — shared shell (headers, scroll container) around whichever rows
   * (Scheduled or Bench) the caller hands it; `section` is threaded straight to `renderPersonaRow`
   * (PLAN T128). */
  function renderPersonaTable(rows: PersonaDto[], section: "scheduled" | "bench"): ReactNode {
    return (
      // AC2 (SPEC F28.13): scrolls sideways inside this container at 390px — the page body
      // itself never does.
      <div className="mt-3 overflow-x-auto">
        <table className="w-full border-collapse text-[0.85rem]">
          <thead>
            <tr className="border-b-2 border-line text-left">
              <th scope="col" className={HEADER_CELL}>
                Name
              </th>
              <th scope="col" className={HEADER_CELL}>
                Style
              </th>
              <th scope="col" className={HEADER_CELL}>
                Voice
              </th>
              <th scope="col" className={HEADER_CELL}>
                Actions
              </th>
            </tr>
          </thead>
          <tbody>{rows.map((persona) => renderPersonaRow(persona, section))}</tbody>
        </table>
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-6">
      <section
        aria-label={isSectionEditing ? "Edit persona" : "Create persona"}
        className="rounded-[6px] border border-line bg-surface p-5"
      >
        <h2 className="font-display text-[1.1rem] text-ink">
          {isSectionEditing ? "Edit persona" : "New persona"}
        </h2>

        <form
          onSubmit={(e) => {
            void handleSubmit(e);
          }}
          className="mt-4 flex flex-col gap-4"
        >
          <div className="flex flex-col gap-1.5">
            <label htmlFor="persona-name" className={FIELD_LABEL_CLASSES}>
              Name
            </label>
            <input
              id="persona-name"
              ref={nameFieldRef}
              type="text"
              value={form.name}
              onChange={(e) => {
                const name = e.currentTarget.value;
                setForm((prev) => ({ ...prev, name }));
              }}
              disabled={isSaving}
              className={FIELD_INPUT_CLASSES}
            />
          </div>

          {/* Worn face (SPEC F128.5/.6/.9, STORY-333, PLAN T296) — only once a persona actually
              HAS an id to write against: the create-mode draft has none yet, so upload/remove/
              apply-from-pack all wait for the first save, the same way `PersonaPreview`'s own
              "saved" target only exists post-create. */}
          {mode.kind === "edit" && editingPersona !== null && (
            <div className="flex flex-col gap-4 rounded-[6px] border border-line bg-surface-2 p-3">
              <PersonaFaceEditor
                personaId={editingPersona.id}
                personaName={editingPersona.name}
                version={avatarVersion.get(editingPersona.id) ?? 0}
                onChanged={() => bumpAvatarVersion(editingPersona.id)}
              />
              <div className="flex flex-col gap-1.5">
                <span className={FIELD_LABEL_CLASSES}>Apply a face from an installed pack</span>
                <PersonaAvatarPackPicker
                  personaId={editingPersona.id}
                  personaSlug={editingPersona.slug}
                  personaName={editingPersona.name}
                  onApplied={() => bumpAvatarVersion(editingPersona.id)}
                />
              </div>
            </div>
          )}

          {mode.kind === "edit" && mode.cardNarrative ? (
            // gh-#256: a catalog-hired persona's narrative lives in its card soul (with the
            // "Style:" line embedded), not the legacy Backstory/Style columns — which are blank on
            // purpose. Edit the soul directly; quirks/lore render read-only below (they're card
            // content this form doesn't author — re-hiring/importing the card is what changes them).
            <div className="flex flex-col gap-1.5">
              <label htmlFor="persona-soul" className={FIELD_LABEL_CLASSES}>
                Soul (backstory &amp; style — from the hired card)
              </label>
              <textarea
                id="persona-soul"
                rows={6}
                value={form.soul}
                onChange={(e) => {
                  const soul = e.currentTarget.value;
                  setForm((prev) => ({ ...prev, soul }));
                }}
                disabled={isSaving}
                className={`${FIELD_INPUT_CLASSES} resize-y py-2`}
              />
            </div>
          ) : (
            <>
              <div className="flex flex-col gap-1.5">
                <label htmlFor="persona-backstory" className={FIELD_LABEL_CLASSES}>
                  Backstory
                </label>
                <textarea
                  id="persona-backstory"
                  rows={3}
                  value={form.backstory}
                  onChange={(e) => {
                    const backstory = e.currentTarget.value;
                    setForm((prev) => ({ ...prev, backstory }));
                  }}
                  disabled={isSaving}
                  className={`${FIELD_INPUT_CLASSES} resize-y py-2`}
                />
              </div>

              <div className="flex flex-col gap-1.5">
                <label htmlFor="persona-style" className={FIELD_LABEL_CLASSES}>
                  Style
                </label>
                <textarea
                  id="persona-style"
                  rows={3}
                  value={form.style}
                  onChange={(e) => {
                    const style = e.currentTarget.value;
                    setForm((prev) => ({ ...prev, style }));
                  }}
                  disabled={isSaving}
                  className={`${FIELD_INPUT_CLASSES} resize-y py-2`}
                />
              </div>
            </>
          )}

          {mode.kind === "edit" && mode.cardNarrative && (mode.quirks.length > 0 || mode.lore.length > 0) && (
            <div className="flex flex-col gap-3 rounded-[6px] border border-line bg-surface-2 p-3">
              {mode.quirks.length > 0 && (
                <div>
                  <p className={FIELD_LABEL_CLASSES}>Quirks (from the card — edit via re-hire)</p>
                  <ul className="mt-1.5 list-disc pl-5 text-[0.82rem] text-ink">
                    {mode.quirks.map((quirk) => (
                      <li key={quirk}>{quirk}</li>
                    ))}
                  </ul>
                </div>
              )}
              {mode.lore.length > 0 && (
                <div>
                  <p className={FIELD_LABEL_CLASSES}>Lore (from the card — edit via re-hire)</p>
                  <ul className="mt-1.5 list-disc pl-5 text-[0.82rem] text-ink">
                    {mode.lore.map((entry) => (
                      <li key={entry}>{entry}</li>
                    ))}
                  </ul>
                </div>
              )}
            </div>
          )}

          <DjColorPicker
            idPrefix="persona-colour"
            value={form.color}
            onChange={(color) => setForm((prev) => ({ ...prev, color }))}
            disabled={isSaving}
          />

          {voiceWarning !== null && (
            <p role="alert" className="text-[0.82rem] text-danger">
              Voice &quot;{voiceWarning.voiceId}&quot; from the imported card isn&apos;t available on
              this station — the persona is using the station default.{" "}
              <a href="#persona-voice" className="font-semibold underline">
                Pick a voice below
              </a>
              .
            </p>
          )}

          {voiceEngines.kind === "loaded" ? (
            <div id="persona-voice" className="flex flex-col gap-1.5">
              <p className={FIELD_LABEL_CLASSES}>Voice</p>
              <EngineVoicePickers
                engines={voiceEngines.data}
                voices={form.voices}
                onChange={(voices) =>
                  setForm((prev) => ({ ...prev, voices, voice: voices[prev.ownEngine] ?? "" }))
                }
                disabled={isSaving}
                idPrefix="persona-voice"
                emptyLabel="None"
                quietWhenEmpty
              />
            </div>
          ) : (
            <VoiceControl
              id="persona-voice"
              value={form.voice}
              onChange={(voice) => setForm((prev) => ({ ...prev, voice }))}
              disabled={isSaving}
            />
          )}

          <div className="flex flex-wrap gap-2">
            <Button type="submit" disabled={isSaving || isNameBlank}>
              {isSaving ? "Saving…" : isSectionEditing ? "Save changes" : "Create persona"}
            </Button>
            {isSectionEditing && (
              <Button type="button" variant="secondary" onClick={cancelEdit} disabled={isSaving}>
                Cancel
              </Button>
            )}
          </div>
        </form>

        <div className="mt-4 border-t border-line pt-4">
          <PersonaPreview
            target={{
              kind: "draft",
              name: form.name,
              // gh-#256: a card-narrative persona's story is its soul — previewing the legacy
              // (blank) backstory would render a personality-free draft. Display/preview-only
              // mapping; the PATCH body never copies soul into backstory.
              backstory: mode.kind === "edit" && mode.cardNarrative ? form.soul : form.backstory,
              style: form.style,
              voice: form.voice,
            }}
          />
        </div>
      </section>

      <section aria-label="Import persona" className="rounded-[6px] border border-line bg-surface p-5">
        <h2 className="font-display text-[1.1rem] text-ink">Import a persona</h2>
        <div className="mt-4">
          <PersonaImportPanel
            onImported={() => {
              void refreshPersonas();
            }}
          />
        </div>
      </section>

      <section aria-label="Personas">
        <div className="flex flex-wrap items-center justify-between gap-3">
          <h2 className="font-display text-[1.1rem] text-ink">Personas</h2>
          {/* Bulk apply-suggested (SPEC F128.5, STORY-333, PLAN T296) — the roster toolbar, the
              smaller honest surface (this page already has the full roster + slugs in hand; a
              Community Catalog avatar pack card would need its OWN persona-roster fetch to compute
              the identical mapping). Opens BulkApplySuggestedModal — no request fires until its own
              Confirm. */}
          <div className="flex flex-wrap gap-2">
            {/* "Draft lore for thin DJs" (SPEC F218.49, T741): drafts lore for every DJ with fewer than
                3 live notes, one DJ at a time. */}
            <DraftThinLoreButton personas={personas} refreshKey={loreCountsKey} onDrafted={refreshMemorySections} />
            <Button type="button" variant="secondary" onClick={() => setShowBulkApplyModal(true)}>
              Apply suggested faces
            </Button>
          </div>
        </div>

        {personas.length === 0 ? (
          <EmptyState
            className="mt-4"
            title="No DJ personas yet"
            reason="Create the first persona above to give the station a voice."
            cta={{ label: "Start writing", onClick: focusNameField }}
          />
        ) : (
          <div className="mt-4 flex flex-col gap-6">
            <div>
              <h3 className="text-[0.7rem] font-semibold uppercase tracking-[0.12em] text-accent-2">
                Scheduled
              </h3>
              {scheduledPersonas.length === 0 ? (
                <p className="mt-2 text-[0.85rem] text-mute">No personas are scheduled yet.</p>
              ) : (
                renderPersonaTable(scheduledPersonas, "scheduled")
              )}
            </div>
            <div>
              <h3 className="text-[0.7rem] font-semibold uppercase tracking-[0.12em] text-accent-2">
                Bench
              </h3>
              {benchPersonas.length === 0 ? (
                <p className="mt-2 text-[0.85rem] text-mute">Every persona is scheduled.</p>
              ) : (
                renderPersonaTable(benchPersonas, "bench")
              )}
            </div>
          </div>
        )}
      </section>

      {firingPersona !== null && (
        <FireModal
          persona={firingPersona}
          isFiring={isFiring}
          onCancel={() => setFiringPersona(null)}
          onConfirmFire={() => {
            void handleFireConfirm();
          }}
        />
      )}

      {showBulkApplyModal && (
        <BulkApplySuggestedModal
          personas={personas}
          onClose={() => setShowBulkApplyModal(false)}
          onApplied={bumpAvatarVersion}
        />
      )}
    </div>
  );
}
