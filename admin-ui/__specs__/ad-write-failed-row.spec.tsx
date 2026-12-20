// @jest-environment jsdom
// gh-#1199 — a draft whose write job failed says so on its list row, without opening the spot.

jest.mock("next/navigation", () => ({
  ...jest.requireActual<typeof import("next/navigation")>("next/navigation"),
  useRouter: jest.fn(() => ({ refresh: jest.fn() })),
}));

import { describe, it, expect, jest, beforeAll, afterEach } from "@jest/globals";
import { cleanup, render, screen } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { ConfirmDialogProvider } from "@/components/ui/confirm-dialog";
import type { AdSpotDto, AdSpotJobDto } from "@/lib/ads-api";
import type { AdSpotRow as AdSpotRowComponent } from "../app/(authed)/ads/AdSpotRow";

let AdSpotRow: typeof AdSpotRowComponent;

beforeAll(async () => {
  ({ AdSpotRow } = await import("../app/(authed)/ads/AdSpotRow"));
});

afterEach(cleanup);

const AT = "2026-12-20T18:20:00Z";
const MARKER = "Writing the script failed. Open the spot and click Write it for me to try again.";

function job(overrides: Partial<AdSpotJobDto>): AdSpotJobDto {
  return { kind: null, failedKind: null, startedAt: null, waitingForStation: false, error: null, ...overrides };
}

function adSpot(overrides: Partial<AdSpotDto> = {}): AdSpotDto {
  return {
    id: 43,
    sponsorId: 1,
    sponsorName: "Wire Diner",
    sponsor: { id: 1, name: "Wire Diner", paused: false },
    title: "Open late",
    brief: null,
    script: null,
    source: "llm",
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

function renderRow(spot: AdSpotDto): void {
  render(
    <ConfirmDialogProvider>
      <AdSpotRow spot={spot} onChanged={() => {}} onEdit={() => {}} />
    </ConfirmDialogProvider>
  );
}

describe("Feature: a failed write shows on the list row (gh-#1199)", () => {
  describe("Scenario: a draft whose write failed", () => {
    it("says the writing failed and how to try again", () => {
      renderRow(adSpot({ job: job({ failedKind: "write", error: "The station couldn't reach its writing model." }) }));

      expect(screen.getByText(MARKER)).toBeInTheDocument();
    });
  });

  describe("Scenario: a draft whose preview failed", () => {
    it("does not say the writing failed", () => {
      renderRow(adSpot({ job: job({ failedKind: "preview", error: "Render failed." }) }));

      expect(screen.queryByText(MARKER)).not.toBeInTheDocument();
    });
  });

  describe("Scenario: a draft with a job in flight", () => {
    it("does not say the writing failed", () => {
      renderRow(adSpot({ job: job({ kind: "write", failedKind: "write", startedAt: AT }) }));

      expect(screen.queryByText(MARKER)).not.toBeInTheDocument();
    });
  });

  describe("Scenario: a clean draft", () => {
    it("does not say the writing failed", () => {
      renderRow(adSpot());

      expect(screen.queryByText(MARKER)).not.toBeInTheDocument();
    });
  });
});
