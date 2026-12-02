// @jest-environment jsdom
// gh-#695 — the dashboard's Ads tile: drafts waiting for approval, the rest on one line, a link to the Ads page.
//
// StatusTiles is prop-driven, so it renders directly with a built `status` (dashboard-gardener-tile.spec.tsx's idiom).

import { describe, it, expect, afterEach } from "@jest/globals";
import { render, screen, cleanup } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { StatusTiles } from "../app/(authed)/dashboard/StatusTiles";
import type { StatusResponse } from "@/lib/broadcast-api";

function makeStatus(ads: StatusResponse["ads"]): StatusResponse {
  return {
    startedAt: "2026-01-01T08:00:00.000Z",
    catalog: { ready: 10, enriching: 0, failed: 0, unavailable: 0 },
    safeScope: { libraryIds: [1], playable: 5 },
    llm: { enabled: false, model: null, activePersona: null, lastOutcome: null, lastAttemptAt: null },
    voice: { engine: "kokoro", degraded: false, reason: null, checkedAt: null },
    ads,
  };
}

function adsTile(): HTMLElement {
  return screen.getByRole("link", { name: /^Ads/ });
}

afterEach(() => {
  cleanup();
});

describe("Feature: the Ads tile on the dashboard (gh-#695)", () => {
  describe("Scenario: counts from /api/status ads", () => {
    it("leads with the drafts waiting for approval", () => {
      render(<StatusTiles status={makeStatus({ draft: 4, approved: 1, rendering: 2, ready: 7, failed: 0 })} error={false} />);
      expect(adsTile()).toHaveTextContent("4 drafts to approve");
    });

    it("says 'draft' for exactly one", () => {
      render(<StatusTiles status={makeStatus({ draft: 1, approved: 0, rendering: 0, ready: 0, failed: 0 })} error={false} />);
      expect(adsTile()).toHaveTextContent("1 draft to approve");
    });

    it("sums approved and rendering as 'being made', then ready and failed", () => {
      render(<StatusTiles status={makeStatus({ draft: 0, approved: 1, rendering: 2, ready: 7, failed: 3 })} error={false} />);
      expect(adsTile()).toHaveTextContent("3 being made · 7 ready · 3 failed");
    });

    it("links to the Ads page", () => {
      render(<StatusTiles status={makeStatus({ draft: 0, approved: 0, rendering: 0, ready: 0, failed: 0 })} error={false} />);
      expect(adsTile()).toHaveAttribute("href", "/ads");
    });
  });

  describe("Scenario: a failed spot", () => {
    it("turns the tile amber", () => {
      render(<StatusTiles status={makeStatus({ draft: 0, approved: 0, rendering: 0, ready: 0, failed: 1 })} error={false} />);
      expect(adsTile()).toHaveClass("border-caution");
    });

    it("stays neutral with no failures", () => {
      render(<StatusTiles status={makeStatus({ draft: 2, approved: 0, rendering: 0, ready: 0, failed: 0 })} error={false} />);
      expect(adsTile()).toHaveClass("border-line");
    });
  });

  describe("Scenario: counts unavailable", () => {
    it("reads unavailable when the api could not count", () => {
      render(<StatusTiles status={makeStatus(null)} error={false} />);
      expect(adsTile()).toHaveTextContent(/unavailable/i);
    });

    it("reads unavailable on an older api without the block", () => {
      render(<StatusTiles status={makeStatus(undefined)} error={false} />);
      expect(adsTile()).toHaveTextContent(/unavailable/i);
    });
  });
});
