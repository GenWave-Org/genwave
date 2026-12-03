// @jest-environment jsdom
// gh-#261 — A DJ's colour on every surface: schedule grid + palette, roster row, editor picker, catalog shelf
// swatch and card review row. The host resolves `displayColor`; the UI only maps a token to a class.

jest.mock("next/navigation", () => ({
  ...jest.requireActual<typeof import("next/navigation")>("next/navigation"),
  useRouter: jest.fn(),
}));

import { describe, it, expect, beforeEach, afterEach, jest } from "@jest/globals";
import { render, screen, fireEvent, waitFor, within } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import type { useRouter } from "next/navigation";
import { installRouteMap, type FetchMock } from "./fetch-route-harness";
import { ConfirmDialogProvider } from "@/components/ui/confirm-dialog";
import { Toaster } from "@/components/ui/toast";
import { ScheduleEditor } from "../app/(authed)/schedule/ScheduleEditor";
import type { RosterPersonaDto, ScheduleWeekDto } from "../app/(authed)/schedule/types";
import { PersonasClient } from "../app/(authed)/personas/PersonasClient";
import type { PersonaDto } from "../app/(authed)/personas/types";
import { PersonaCardReviewModal } from "../app/(authed)/_components/PersonaCardReviewModal";
import { parsePersonaCardReview } from "../app/(authed)/_components/persona-card-review";
import type { CatalogShelfEntryDto } from "../app/(authed)/persona-catalog/types";
import type { PersonaCatalogClient as PersonaCatalogClientType } from "../app/(authed)/persona-catalog/PersonaCatalogClient";

const mockedUseRouter = jest
  .requireMock<{ useRouter: typeof useRouter }>("next/navigation")
  .useRouter as jest.MockedFunction<typeof useRouter>;

// ---------------------------------------------------------------------------
// Schedule: the grid and the palette paint from displayColor, not from the id
// ---------------------------------------------------------------------------

const REX: RosterPersonaDto = { id: 1, name: "Radio Rex", displayColor: "teal" };
const NOVA: RosterPersonaDto = { id: 2, name: "Nova", displayColor: "pink" };
// Same id modulo 6 as REX: the old id cycle would have given both the same swatch.
const SEVEN: RosterPersonaDto = { id: 7, name: "Seven", displayColor: "brown" };

const WEEK: ScheduleWeekDto = {
  segments: [
    { id: 1, day: 1, startMinute: 0, endMinute: 120, personaId: 1, genres: null, energyMin: null, energyMax: null, showId: null },
    { id: 2, day: 1, startMinute: 120, endMinute: 240, personaId: 2, genres: null, energyMin: null, energyMax: null, showId: null },
    { id: 3, day: 1, startMinute: 240, endMinute: 360, personaId: 7, genres: null, energyMin: null, energyMax: null, showId: null },
  ],
};

describe("Feature: the schedule paints each DJ in their own colour (gh-#261)", () => {
  function renderSchedule(): void {
    render(
      <ConfirmDialogProvider>
        <ScheduleEditor initialWeek={WEEK} personas={[REX, NOVA, SEVEN]} shows={{ kind: "loaded", shows: [] }} />
        <Toaster />
      </ConfirmDialogProvider>
    );
  }

  it("paints grid cells from the persona's displayColor, and never from bg-sched-N", () => {
    renderSchedule();

    expect(screen.getByTestId("schedule-cell-1-0")).toHaveClass("bg-dj-teal", "text-dj-ink");
    expect(screen.getByTestId("schedule-cell-1-4")).toHaveClass("bg-dj-pink");
    expect(screen.getByTestId("schedule-cell-1-8")).toHaveClass("bg-dj-brown");
    for (const testId of ["schedule-cell-1-0", "schedule-cell-1-4", "schedule-cell-1-8"]) {
      expect(screen.getByTestId(testId).className).not.toMatch(/bg-sched-/);
    }
  });

  it("paints the palette swatch with the same colour", () => {
    renderSchedule();

    const palette = screen.getByRole("group", { name: "Roster palette" });
    const swatch = within(screen.getByRole("button", { name: "Nova" })).getByText("", { selector: "span[aria-hidden='true']" });
    expect(palette).toContainElement(swatch);
    expect(swatch).toHaveClass("bg-dj-pink");
  });

  it("shows the default colour for a DJ the host sent no colour for", () => {
    render(
      <ConfirmDialogProvider>
        <ScheduleEditor
          initialWeek={{ segments: [WEEK.segments[0]!] }}
          personas={[{ id: 1, name: "Radio Rex" }]}
          shows={{ kind: "loaded", shows: [] }}
        />
      </ConfirmDialogProvider>
    );

    expect(screen.getByTestId("schedule-cell-1-0")).toHaveClass("bg-dj-blue");
  });
});

// ---------------------------------------------------------------------------
// Personas page: roster swatch + editor picker
// ---------------------------------------------------------------------------

function persona(overrides: Partial<PersonaDto>): PersonaDto {
  return {
    id: 1,
    name: "Radio Rex",
    backstory: "A grizzled late-night jock.",
    style: "Warm.",
    voice: "af_alloy",
    slug: "radio-rex",
    importedFrom: null,
    importedAt: null,
    soul: "Backstory: x\nStyle: Warm.",
    quirks: [],
    lore: [],
    ...overrides,
  };
}

function makeFetchMock(saved: PersonaDto): FetchMock {
  return installRouteMap(
    { [`PATCH /api/personas/${saved.id}`]: { status: 200, body: saved } },
    { defaults: { "GET /api/voices": { status: 200, body: ["af_alloy"] } }, fallback: "throw" }
  );
}

function lastPatchBody(mockFetch: FetchMock, id: number): Record<string, unknown> {
  const call = [...mockFetch.mock.calls]
    .reverse()
    .find(([input, init]) => String(input) === `/api/personas/${id}` && (init?.method ?? "GET").toUpperCase() === "PATCH");
  if (call === undefined) throw new Error("PATCH was never called");
  return JSON.parse(String(call[1]?.body)) as Record<string, unknown>;
}

function renderRoster(personas: PersonaDto[]): void {
  render(
    <ConfirmDialogProvider>
      <PersonasClient initialPersonas={personas} />
      <Toaster />
    </ConfirmDialogProvider>
  );
}

function clickEdit(name: string): void {
  const row = screen.getByText(name).closest("tr");
  if (row === null) throw new Error(`no roster row for ${name}`);
  fireEvent.click(within(row).getByRole("button", { name: /edit/i }));
}

async function save(): Promise<void> {
  fireEvent.click(screen.getByRole("button", { name: "Save changes" }));
  await waitFor(() => {
    expect(screen.queryByRole("button", { name: "Saving…" })).not.toBeInTheDocument();
  });
}

describe("Feature: the roster shows each DJ's colour (gh-#261)", () => {
  let originalFetch: typeof fetch;
  beforeEach(() => {
    originalFetch = global.fetch;
  });
  afterEach(() => {
    global.fetch = originalFetch;
    jest.clearAllMocks();
  });

  it("puts a named colour swatch on each DJ row", () => {
    makeFetchMock(persona({}));
    renderRoster([persona({ displayColor: "purple" }), persona({ id: 2, name: "Nova", slug: "nova", displayColor: "green" })]);

    const rex = screen.getByTestId("persona-colour-Radio Rex");
    expect(rex).toHaveClass("bg-dj-purple");
    expect(rex).toHaveAccessibleName("Colour: Purple");
    expect(screen.getByTestId("persona-colour-Nova")).toHaveClass("bg-dj-green");
  });
});

describe("Feature: the editor's Colour picker (gh-#261)", () => {
  let originalFetch: typeof fetch;
  beforeEach(() => {
    originalFetch = global.fetch;
  });
  afterEach(() => {
    global.fetch = originalFetch;
    jest.clearAllMocks();
  });

  it("is a radio group named Colour: Automatic first, then ten named colours, with help text", () => {
    makeFetchMock(persona({}));
    renderRoster([persona({})]);
    clickEdit("Radio Rex");

    const group = screen.getByRole("group", { name: "Colour" });
    expect(within(group).getAllByRole("radio")).toHaveLength(11);
    expect(within(group).getAllByRole("radio")[0]).toHaveAccessibleName("Automatic");
    expect(within(group).getAllByRole("radio")[1]).toHaveAccessibleName("Red");
    expect(within(group).getAllByRole("radio")[10]).toHaveAccessibleName("Brown");
    expect(screen.getByText("Shown on the schedule and the DJ list.")).toBeInTheDocument();
  });

  it("selects Automatic when no colour is stored, and the stored colour otherwise", () => {
    makeFetchMock(persona({}));
    renderRoster([persona({}), persona({ id: 2, name: "Nova", slug: "nova", color: "pink", displayColor: "pink" })]);

    clickEdit("Radio Rex");
    expect(screen.getByRole("radio", { name: "Automatic" })).toBeChecked();

    clickEdit("Nova");
    expect(screen.getByRole("radio", { name: "Pink" })).toBeChecked();
  });

  it("picking a colour PATCHes color: <token> and no clear", async () => {
    const mockFetch = makeFetchMock(persona({ color: "teal", displayColor: "teal" }));
    renderRoster([persona({})]);

    clickEdit("Radio Rex");
    fireEvent.click(screen.getByRole("radio", { name: "Teal" }));
    await save();

    const body = lastPatchBody(mockFetch, 1);
    expect(body["color"]).toBe("teal");
    expect(body).not.toHaveProperty("clear");
  });

  it("picking Automatic over a stored colour PATCHes clear: [\"color\"] and no color", async () => {
    const stored = persona({ color: "teal", displayColor: "teal" });
    const mockFetch = makeFetchMock(persona({}));
    renderRoster([stored]);

    clickEdit("Radio Rex");
    fireEvent.click(screen.getByRole("radio", { name: "Automatic" }));
    await save();

    const body = lastPatchBody(mockFetch, 1);
    expect(body["clear"]).toEqual(["color"]);
    expect(body).not.toHaveProperty("color");
  });

  it("leaving the picker untouched sends neither color nor clear", async () => {
    const stored = persona({ color: "teal", displayColor: "teal" });
    const mockFetch = makeFetchMock(stored);
    renderRoster([stored]);

    clickEdit("Radio Rex");
    await save();

    const body = lastPatchBody(mockFetch, 1);
    expect(body).not.toHaveProperty("color");
    expect(body).not.toHaveProperty("clear");
  });

  it("Automatic with nothing stored is also untouched, so no clear is sent", async () => {
    const mockFetch = makeFetchMock(persona({}));
    renderRoster([persona({})]);

    clickEdit("Radio Rex");
    fireEvent.click(screen.getByRole("radio", { name: "Red" }));
    fireEvent.click(screen.getByRole("radio", { name: "Automatic" }));
    await save();

    expect(lastPatchBody(mockFetch, 1)).not.toHaveProperty("clear");
  });
});

// ---------------------------------------------------------------------------
// Catalog shelf + card review
// ---------------------------------------------------------------------------

describe("Feature: the catalog shelf shows a DJ's colour (gh-#261)", () => {
  let PersonaCatalogClient: typeof PersonaCatalogClientType;
  beforeEach(async () => {
    mockedUseRouter.mockReturnValue({ push: jest.fn() } as unknown as ReturnType<typeof useRouter>);
    ({ PersonaCatalogClient } = await import("../app/(authed)/persona-catalog/PersonaCatalogClient"));
  });

  function entry(slug: string, color?: string): CatalogShelfEntryDto {
    return { slug, kind: "persona", audience: "everyone", bestFor: [], preview: null, fontByteTotal: null, fontFamily: null, color };
  }

  it("paints a swatch on each persona card from the resolved colour", () => {
    render(
      <PersonaCatalogClient
        activeKind="persona"
        initialIndex={{ entries: [entry("late-night-lena", "teal"), entry("old-host-dj")], fetchedAt: "2026-12-03T00:00:00Z", unreachable: false }}
      />
    );

    const lena = screen.getByTestId("shelf-colour-late-night-lena");
    expect(lena).toHaveClass("bg-dj-teal");
    expect(lena).toHaveAttribute("aria-hidden", "true");
    // An older host sends none: the default colour, never a missing swatch.
    expect(screen.getByTestId("shelf-colour-old-host-dj")).toHaveClass("bg-dj-blue");
  });
});

describe("Feature: the card review names the colour (gh-#261)", () => {
  const card = (extra: Record<string, unknown>): string =>
    JSON.stringify({ schemaVersion: 1, name: "Radio Rex", tagline: "t", soul: "s", ...extra });

  function renderReview(cardText: string): void {
    render(<PersonaCardReviewModal cardText={cardText} onCancel={() => undefined} onImported={() => undefined} />);
  }

  it("shows a Colour row naming the card's colour, and does not list it as an unknown field", async () => {
    renderReview(card({ color: "indigo" }));

    const heading = await screen.findByRole("heading", { name: "Colour" });
    expect(heading.parentElement).toHaveTextContent("Indigo");
    expect(parsePersonaCardReview(card({ color: "indigo" }))?.otherFields).not.toHaveProperty("color");
  });

  it("says Automatic when the card names no colour", async () => {
    renderReview(card({}));

    const heading = await screen.findByRole("heading", { name: "Colour" });
    expect(heading.parentElement).toHaveTextContent("Automatic");
  });
});
