// @jest-environment jsdom
// gh-#705 — every ad row can show its script, read-only, not only the editable draft/failed rows.

jest.mock("next/navigation", () => ({
  ...jest.requireActual<typeof import("next/navigation")>("next/navigation"),
  useRouter: jest.fn(() => ({ refresh: jest.fn() })),
}));

import { describe, it, expect, jest, beforeAll, afterEach } from "@jest/globals";
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { ConfirmDialogProvider } from "@/components/ui/confirm-dialog";
import type { AdSpotDto, AdState } from "@/lib/ads-api";
import type { AdSpotRow as AdSpotRowComponent } from "../app/(authed)/ads/AdSpotRow";

let AdSpotRow: typeof AdSpotRowComponent;

beforeAll(async () => {
  ({ AdSpotRow } = await import("../app/(authed)/ads/AdSpotRow"));
});

afterEach(cleanup);

const AT = "2026-09-26T14:05:00Z";

function adSpot(overrides: Partial<AdSpotDto> = {}): AdSpotDto {
  return {
    id: 18,
    sponsorId: 1,
    sponsorName: "Acme",
    sponsor: { id: 1, name: "Acme", paused: false },
    title: "Acme spring sale",
    brief: null,
    script: "ANNOUNCER: Spring sale at Acme.\nVOICE1: Everything must go.",
    source: "llm",
    packSlug: null,
    spotSeconds: 30,
    voicePlan: null,
    bedMediaId: null,
    state: "ready",
    failReason: null,
    mediaId: 2596,
    createdAt: AT,
    stateChangedAt: AT,
    renderedAt: AT,
    retiredAt: null,
    version: "1",
    job: null,
    preview: null,
    renderWithinMinutes: null,
    ...overrides,
  };
}

function renderRow(spot: AdSpotDto): HTMLElement {
  render(
    <ConfirmDialogProvider>
      <AdSpotRow spot={spot} onChanged={() => {}} onEdit={() => {}} />
    </ConfirmDialogProvider>
  );
  return screen.getByText(spot.title).closest("div.py-3") as HTMLElement;
}

const STATES: AdState[] = ["ready", "approved", "rendering", "draft", "failed", "retired"];

describe("Feature: an ad's script is readable from its row", () => {
  describe("Scenario: a spot with a script", () => {
    it.each(STATES)("a %s spot offers its script", (state) => {
      const row = renderRow(adSpot({ state }));

      expect(within(row).getByRole("button", { name: "Script" })).toBeInTheDocument();
    });

    it("keeps the script hidden until asked", () => {
      const row = renderRow(adSpot());

      expect(within(row).queryByLabelText("Script")).not.toBeInTheDocument();
    });

    it("shows every line of the script when opened", () => {
      const row = renderRow(adSpot());

      fireEvent.click(within(row).getByRole("button", { name: "Script" }));

      expect(within(row).getByLabelText("Script")).toHaveTextContent(
        "ANNOUNCER: Spring sale at Acme. VOICE1: Everything must go."
      );
      expect(within(row).getByRole("button", { name: "Hide script" })).toHaveAttribute("aria-expanded", "true");
    });

    it("hides it again", () => {
      const row = renderRow(adSpot());

      fireEvent.click(within(row).getByRole("button", { name: "Script" }));
      fireEvent.click(within(row).getByRole("button", { name: "Hide script" }));

      expect(within(row).queryByLabelText("Script")).not.toBeInTheDocument();
    });
  });

  describe("Scenario: a spot with no script yet", () => {
    it.each([null, "   "])("offers no script button (%p)", (script) => {
      const row = renderRow(adSpot({ state: "draft", script }));

      expect(within(row).queryByRole("button", { name: "Script" })).not.toBeInTheDocument();
    });
  });
});
