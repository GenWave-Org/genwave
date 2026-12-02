// @jest-environment jsdom
// gh-#884 — the Engine settings tile (SPEC F213.5–F213.6): does the engine run the saved engine settings?
//
// Runner: Jest (jsdom) + @testing-library/react. StatusTiles is prop-driven; the label read off GET /api/settings
// is the tile's only fetch, mocked on global.fetch.

import { describe, it, expect, afterEach, jest } from "@jest/globals";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { StatusTiles } from "../app/(authed)/dashboard/StatusTiles";
import type { EngineSettingsStatus, StatusResponse } from "@/lib/broadcast-api";

function makeStatus(engine?: EngineSettingsStatus): StatusResponse {
  return {
    startedAt: "2026-01-01T08:00:00.000Z",
    catalog: { ready: 10, enriching: 0, failed: 0, unavailable: 0 },
    safeScope: { libraryIds: [1], playable: 5 },
    llm: { enabled: false, model: null, activePersona: null, lastOutcome: null, lastAttemptAt: null },
    voice: { engine: "kokoro", degraded: false, reason: null, checkedAt: null },
    ...(engine !== undefined ? { engine } : {}),
  };
}

function tile(): HTMLElement {
  return screen.getByRole("group", { name: "Engine settings" });
}

function mockSettings(response: Partial<Response> & { json?: () => Promise<unknown> }): jest.Mock {
  const fetchMock = jest.fn(async () => response as Response);
  global.fetch = fetchMock as unknown as typeof fetch;
  return fetchMock;
}

afterEach(() => {
  cleanup();
  jest.restoreAllMocks();
});

describe("Feature: The dashboard says whether the engine runs the saved settings", () => {
  it("shows In sync with the success border and reads no settings", () => {
    const fetchMock = mockSettings({ ok: true, json: async () => [] });
    render(<StatusTiles status={makeStatus({ settings: "inSync", differs: [] })} error={false} />);

    expect(tile().className).toMatch(/\bborder-success\b/);
    expect(screen.getByText("In sync")).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("names each waiting setting by its Settings-page label and gives the restart command", async () => {
    mockSettings({
      ok: true,
      json: async () => [
        { key: "GW_XFADE_MAX", value: "9", label: "Longest song overlap" },
        { key: "GW_SAFE_GAP_SECONDS", value: "3", label: "Station sounds gap" },
      ],
    });
    render(
      <StatusTiles
        status={makeStatus({ settings: "restartNeeded", differs: ["GW_XFADE_MAX", "GW_SAFE_GAP_SECONDS"] })}
        error={false}
      />,
    );

    expect(tile().className).toMatch(/\bborder-caution\b/);
    expect(screen.getByText("Restart the engine to apply")).toBeInTheDocument();
    expect(await screen.findByText("Longest song overlap")).toBeInTheDocument();
    expect(screen.getByText("Station sounds gap")).toBeInTheDocument();
    expect(screen.getByText("docker compose restart engine")).toBeInTheDocument();
  });

  it("falls back to the setting key when the settings read fails", async () => {
    const fetchMock = mockSettings({ ok: false, status: 500 });
    render(<StatusTiles status={makeStatus({ settings: "restartNeeded", differs: ["GW_XFADE_MIN"] })} error={false} />);

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1));
    expect(screen.getByText("GW_XFADE_MIN")).toBeInTheDocument();
  });

  it("shows Unknown on a neutral border when the engine did not answer", () => {
    mockSettings({ ok: true, json: async () => [] });
    render(<StatusTiles status={makeStatus({ settings: "unknown", differs: [] })} error={false} />);

    expect(tile().className).toMatch(/\bborder-line\b/);
    expect(screen.getByText(/^Unknown/)).toBeInTheDocument();
  });

  it("reads as unavailable on an api that predates the engine block", () => {
    render(<StatusTiles status={makeStatus()} error={false} />);

    expect(tile()).toHaveTextContent(/unavailable/i);
  });
});
