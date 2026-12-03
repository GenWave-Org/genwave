// @jest-environment jsdom
// gh-#273 — I can read the system prompt a DJ's breaks share, from the Personas page.
// The host composes it (tests/GenWave.Host.Tests/Specs/Gh273_DjPromptView.cs); this drives the real PersonasClient.

import { describe, it, expect, beforeEach, afterEach } from "@jest/globals";
import { installRouteMap } from "./fetch-route-harness";
import { render, screen, fireEvent, act, within } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { ConfirmDialogProvider } from "@/components/ui/confirm-dialog";
import { Toaster } from "@/components/ui/toast";
import { PersonasClient } from "../app/(authed)/personas/PersonasClient";
import type { PersonaDto } from "../app/(authed)/personas/types";

const REX: PersonaDto = {
  id: 1,
  name: "Radio Rex",
  backstory: "",
  style: "",
  voice: "af_alloy",
  slug: "radio-rex",
  importedFrom: null,
  importedAt: null,
  soul: "A grizzled late-night jock.",
  quirks: ["says 'night owls'"],
  lore: [],
};

const PROMPT = "You are a radio DJ writing live station patter. <b>not markup</b>\n\nA grizzled late-night jock.";

async function renderAndOpen(promptStatus: number): Promise<void> {
  installRouteMap(
    { "GET /api/personas/1/prompt": { status: promptStatus, body: { systemPrompt: PROMPT, quirkCount: 3 } } },
    { defaults: { "GET /api/voices": { status: 200, body: [] } } }
  );
  render(
    <ConfirmDialogProvider>
      <PersonasClient initialPersonas={[REX]} />
      <Toaster />
    </ConfirmDialogProvider>
  );
  await act(async () => {
    fireEvent.click(screen.getByRole("button", { name: "Show prompt for Radio Rex" }));
  });
}

describe("gh-#273: the DJ's prompt, read-only", () => {
  let originalFetch: typeof fetch;
  beforeEach(() => {
    originalFetch = global.fetch;
  });
  afterEach(() => {
    global.fetch = originalFetch;
  });

  it("Prompt opens the shared prompt as plain text, with what each break adds", async () => {
    await renderAndOpen(200);

    const pre = await screen.findByLabelText("System prompt for Radio Rex");
    expect(pre.textContent).toBe(PROMPT);
    expect(pre.querySelector("b")).toBeNull();
    expect(screen.getByText("A few of this DJ's 3 quirks, picked for that break")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Booth log" })).toHaveAttribute("href", "/booth-log");
    expect(within(screen.getByRole("region", { name: "Prompt for Radio Rex" })).queryByRole("textbox")).toBeNull();
  });

  it("the button toggles to Hide prompt and back", async () => {
    await renderAndOpen(200);
    await screen.findByLabelText("System prompt for Radio Rex");

    await act(async () => {
      fireEvent.click(screen.getByRole("button", { name: "Hide prompt for Radio Rex" }));
    });

    expect(screen.queryByLabelText("System prompt for Radio Rex")).toBeNull();
  });

  it("a failed load says unavailable", async () => {
    await renderAndOpen(500);

    expect(await screen.findByText("Prompt — unavailable")).toBeInTheDocument();
  });
});
