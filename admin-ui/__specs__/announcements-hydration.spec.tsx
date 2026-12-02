// The Announcements page's times are formatted in the browser's zone; the server renders in UTC. Formatting on
// both sides gave different text and React threw a hydration error (#418) in production.
import { describe, expect, it } from "@jest/globals";
import { act } from "react";
import { hydrateRoot } from "react-dom/client";
import { renderToString } from "react-dom/server";
import { screen } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { AnnouncementHistoryList } from "@/app/(authed)/announcements/AnnouncementHistoryList";
import { formatUpSince } from "@/lib/format-clock";
import type { AnnouncementHistoryDto } from "@/lib/announcements-api";

const ENTRY: AnnouncementHistoryDto = {
  id: 1,
  message: "Dinner is ready",
  verbatim: false,
  state: "aired",
  declineReason: null,
  collapseCount: 1,
  createdAt: "2026-12-02T18:00:00Z",
  expiresAt: "2026-12-02T19:00:00Z",
  airedAt: "2026-12-02T18:05:00Z",
};

describe("Feature: Announcements times survive hydration", () => {
  it("leaves the times out of the server render", () => {
    const html = renderToString(<AnnouncementHistoryList entries={[ENTRY]} timeZone="America/Edmonton" />);

    expect(html).toContain("Dinner is ready");
    expect(html).not.toContain(formatUpSince(ENTRY.createdAt, { timeZone: "America/Edmonton" }));
  });

  it("hydrates without a mismatch, then shows the times", async () => {
    const ui = <AnnouncementHistoryList entries={[ENTRY]} timeZone="America/Edmonton" />;
    const container = document.createElement("div");
    container.innerHTML = renderToString(ui);
    document.body.appendChild(container);
    const errors: unknown[] = [];

    await act(async () => {
      hydrateRoot(container, ui, { onRecoverableError: (error) => errors.push(error) });
    });

    expect(errors).toEqual([]);
    expect(screen.getByText(formatUpSince(ENTRY.createdAt, { timeZone: "America/Edmonton" }))).toBeInTheDocument();
    expect(screen.getByText(formatUpSince(ENTRY.airedAt!, { timeZone: "America/Edmonton" }))).toBeInTheDocument();
    container.remove();
  });
});
