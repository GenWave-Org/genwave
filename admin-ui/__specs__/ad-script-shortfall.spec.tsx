// @jest-environment jsdom
// gh-#1139 — an owner's ad script far shorter than its spot still saves, with a warning: live in the
// editor and the wizard's Script step, and on a saved spot's row from the server's own check.

jest.mock("next/navigation", () => ({
  ...jest.requireActual<typeof import("next/navigation")>("next/navigation"),
  useRouter: jest.fn(() => ({ refresh: jest.fn() })),
}));

import { describe, it, expect, jest, beforeAll, beforeEach, afterEach } from "@jest/globals";
import { act, cleanup, fireEvent, render, screen } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { ConfirmDialogProvider } from "@/components/ui/confirm-dialog";
import { estimateReadSeconds, shortScriptWarning, shortfallMessage } from "@/lib/ad-script-length";
import type { AdSpotDto } from "@/lib/ads-api";
import type { AdSpotEditor as AdSpotEditorComponent } from "../app/(authed)/ads/AdSpotEditor";
import type { AdSpotRow as AdSpotRowComponent } from "../app/(authed)/ads/AdSpotRow";
import type { ScriptStep as ScriptStepComponent } from "../app/(authed)/ads/steps/ScriptStep";

let AdSpotEditor: typeof AdSpotEditorComponent;
let AdSpotRow: typeof AdSpotRowComponent;
let ScriptStep: typeof ScriptStepComponent;

beforeAll(async () => {
  ({ AdSpotEditor } = await import("../app/(authed)/ads/AdSpotEditor"));
  ({ AdSpotRow } = await import("../app/(authed)/ads/AdSpotRow"));
  ({ ScriptStep } = await import("../app/(authed)/ads/steps/ScriptStep"));
});

beforeEach(() => {
  global.fetch = jest.fn(async () => new Response("[]", { status: 200, headers: { "Content-Type": "application/json" } })) as typeof fetch;
});

afterEach(cleanup);

const AT = "2026-12-05T16:50:54Z";

// The script that aired about 5 s for a 30 s spot: 64 spoken characters.
const ONE_SENTENCE = "ANNOUNCER: Wire Diner is open late. Come in from the cold and stay a while.";
// 240 spoken characters: 16 s, past the 15 s floor.
const LONG_ENOUGH = `ANNOUNCER: ${"a".repeat(120)}\nVOICE1: ${"b".repeat(120)}`;
const SHORT_WARNING = "Reads in about 4s, short for a 30s spot. Aim for at least 15s, or the spot will sound cut off. You can still save it.";

function adSpot(overrides: Partial<AdSpotDto> = {}): AdSpotDto {
  return {
    id: 23,
    sponsorId: 1,
    sponsorName: "Wire Diner",
    sponsor: { id: 1, name: "Wire Diner", paused: false },
    title: "Open late",
    brief: null,
    script: ONE_SENTENCE,
    source: "owner",
    packSlug: null,
    spotSeconds: 30,
    voicePlan: null,
    bedMediaId: null,
    state: "draft",
    failReason: null,
    mediaId: null,
    createdAt: AT,
    stateChangedAt: AT,
    renderedAt: null,
    retiredAt: null,
    version: "1",
    job: null,
    preview: null,
    renderWithinMinutes: null,
    ...overrides,
  };
}

describe("Feature: a script far shorter than its spot is called out (gh-#1139)", () => {
  describe("Scenario: the estimate", () => {
    it("counts the spoken words only, not the speaker", () => {
      expect(estimateReadSeconds("ANNOUNCER: " + "a".repeat(30))).toBe(2);
    });

    it("counts a plain sentence with no speaker in full", () => {
      expect(estimateReadSeconds("a".repeat(45))).toBe(3);
    });

    it("warns under half the spot, and not at or past it", () => {
      expect(shortScriptWarning(ONE_SENTENCE, 30)).toBe(SHORT_WARNING);
      expect(shortScriptWarning(LONG_ENOUGH, 30)).toBeNull();
    });

    it("says nothing for an empty script", () => {
      expect(shortScriptWarning("   ", 30)).toBeNull();
    });
  });

  describe("Scenario: the wizard's Script step", () => {
    function renderStep(spot: AdSpotDto): void {
      render(
        <ScriptStep
          spot={spot}
          onSpotUpdated={jest.fn()}
          onError={jest.fn()}
          onNext={jest.fn()}
          onWrite={jest.fn()}
          onCancelJob={jest.fn()}
          onCancel={jest.fn()}
          onBack={jest.fn()}
        />
      );
    }

    it("warns as the owner types a short script", () => {
      renderStep(adSpot({ script: null }));
      expect(screen.queryByRole("status")).not.toBeInTheDocument();

      fireEvent.change(screen.getByLabelText("Script"), { target: { value: ONE_SENTENCE } });

      expect(screen.getByRole("status")).toHaveTextContent(SHORT_WARNING);
    });

    it("clears the warning once the script is long enough, and Next stays enabled throughout", () => {
      renderStep(adSpot());
      expect(screen.getByRole("button", { name: "Next" })).toBeEnabled();

      fireEvent.change(screen.getByLabelText("Script"), { target: { value: LONG_ENOUGH } });

      expect(screen.queryByText(/short for a/)).not.toBeInTheDocument();
    });
  });

  describe("Scenario: the editor", () => {
    it("warns for a short script and follows the chosen length, with Save still enabled", async () => {
      render(<AdSpotEditor initial={adSpot()} sponsors={[{ id: 1, name: "Wire Diner", paused: false }]} onSaved={jest.fn()} onCancel={jest.fn()} />);
      await act(async () => {}); // let the voice list settle

      expect(screen.getByText(SHORT_WARNING)).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Save" })).toBeEnabled();

      fireEvent.change(screen.getByLabelText("Length"), { target: { value: "15" } });

      expect(screen.getByText(/short for a 15s spot/)).toBeInTheDocument();
    });
  });

  describe("Scenario: a saved spot's row", () => {
    function renderRow(spot: AdSpotDto): void {
      render(
        <ConfirmDialogProvider>
          <AdSpotRow spot={spot} onChanged={() => {}} onEdit={() => {}} />
        </ConfirmDialogProvider>
      );
    }

    it("shows the server's shortfall", () => {
      renderRow(adSpot({ state: "ready", scriptShortfall: { readSeconds: 4.27, minimumSeconds: 15 } }));

      expect(screen.getByText(shortfallMessage(4.27, 15, 30))).toBeInTheDocument();
      expect(screen.queryByText(/You can still save it/)).not.toBeInTheDocument();
    });

    it("shows nothing when the server finds none", () => {
      renderRow(adSpot({ state: "ready", scriptShortfall: null }));

      expect(screen.queryByText(/short for a/)).not.toBeInTheDocument();
    });

    it("shows nothing on a retired spot", () => {
      renderRow(adSpot({ state: "retired", retiredAt: AT, scriptShortfall: { readSeconds: 4.27, minimumSeconds: 15 } }));

      expect(screen.queryByText(/short for a/)).not.toBeInTheDocument();
    });
  });
});
