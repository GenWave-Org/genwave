// @jest-environment jsdom
// gh-#982 — the LLM tile counts stock lines aired because of repeats (last hour), display only

import { describe, it, expect, afterEach } from "@jest/globals";
import { render, screen, cleanup } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { StatusTiles } from "../app/(authed)/dashboard/StatusTiles";
import type { StatusResponse } from "@/lib/broadcast-api";

function makeStatus(repeatStockLines1h: number | null | undefined): StatusResponse {
  return {
    startedAt: "2026-01-01T08:00:00.000Z",
    catalog: { ready: 10, enriching: 0, failed: 0, unavailable: 0 },
    safeScope: { libraryIds: [1], playable: 5 },
    llm: {
      enabled: true,
      model: "mistral-nemo:12b",
      activePersona: null,
      lastOutcome: "ok",
      lastAttemptAt: null,
      repeatStockLines1h,
    },
    voice: { engine: "kokoro", degraded: false, reason: null, checkedAt: null },
  };
}

afterEach(cleanup);

describe("Feature: stock lines from repeats on the LLM tile (gh-#982)", () => {
  it("shows the last hour's count", () => {
    render(<StatusTiles status={makeStatus(4)} error={false} timeZone="UTC" />);
    expect(screen.getByText("Stock lines from repeats: 4 (last hour)")).toBeInTheDocument();
  });

  it("shows a zero, so a quiet hour reads as counted", () => {
    render(<StatusTiles status={makeStatus(0)} error={false} timeZone="UTC" />);
    expect(screen.getByText("Stock lines from repeats: 0 (last hour)")).toBeInTheDocument();
  });

  it("an uncounted hour shows no line, never a made-up zero", () => {
    render(<StatusTiles status={makeStatus(null)} error={false} timeZone="UTC" />);
    expect(screen.queryByText(/Stock lines from repeats/)).not.toBeInTheDocument();
    render(<StatusTiles status={makeStatus(undefined)} error={false} timeZone="UTC" />);
    expect(screen.queryByText(/Stock lines from repeats/)).not.toBeInTheDocument();
  });

  it("many repeats never turn a healthy tile red", () => {
    const quiet = render(<StatusTiles status={makeStatus(0)} error={false} timeZone="UTC" />);
    const quietTile = screen.getByText("Stock lines from repeats: 0 (last hour)").closest("[class*='border']")?.className;
    quiet.unmount();
    render(<StatusTiles status={makeStatus(40)} error={false} timeZone="UTC" />);
    const busyTile = screen.getByText("Stock lines from repeats: 40 (last hour)").closest("[class*='border']")?.className;
    expect(busyTile).toBe(quietTile);
    expect(busyTile).not.toContain("border-danger");
  });
});
