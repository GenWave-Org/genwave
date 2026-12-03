// @jest-environment jsdom
// gh-#539 — shelf cards badge an entry "New" for a week after it was added and "Updated" for a
// week after it changed. The host decides (`CatalogFreshness`); the card only paints `freshness`.

jest.mock("next/navigation", () => ({
  ...jest.requireActual<typeof import("next/navigation")>("next/navigation"),
  useRouter: jest.fn(),
}));

import { describe, it, expect, jest, beforeEach } from "@jest/globals";
import { render, screen, within } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import type { useRouter } from "next/navigation";
import type { CatalogEntryKind, CatalogShelfEntryDto } from "../app/(authed)/persona-catalog/types";
import type { PersonaCatalogClient as PersonaCatalogClientType } from "../app/(authed)/persona-catalog/PersonaCatalogClient";

const mockedUseRouter = jest
  .requireMock<{ useRouter: typeof useRouter }>("next/navigation")
  .useRouter as jest.MockedFunction<typeof useRouter>;

let PersonaCatalogClient: typeof PersonaCatalogClientType;

beforeEach(async () => {
  mockedUseRouter.mockReturnValue({ push: jest.fn() } as unknown as ReturnType<typeof useRouter>);
  ({ PersonaCatalogClient } = await import("../app/(authed)/persona-catalog/PersonaCatalogClient"));
});

function entry(slug: string, kind: CatalogEntryKind, freshness?: "new" | "updated" | null): CatalogShelfEntryDto {
  return { slug, kind, audience: "everyone", bestFor: [], preview: null, fontByteTotal: null, fontFamily: null, freshness };
}

function renderShelf(kind: CatalogEntryKind, entries: CatalogShelfEntryDto[]) {
  render(
    <PersonaCatalogClient
      activeKind={kind}
      initialIndex={{ entries, fetchedAt: "2026-12-02T00:00:00Z", unreachable: false }}
    />
  );
  return screen.getByRole("list", { name: "Community catalog entries" });
}

describe("Feature: New/Updated badges on shelf cards (gh-#539)", () => {
  it("badges a new entry, an updated entry, and leaves the rest bare", () => {
    const shelf = renderShelf("persona", [
      entry("fresh-dj", "persona", "new"),
      entry("tuned-dj", "persona", "updated"),
      entry("old-dj", "persona", null),
      entry("older-host-dj", "persona"),
    ]);

    const card = (name: RegExp) => within(shelf).getByRole("button", { name });
    expect(within(card(/Fresh Dj/i)).getByLabelText("New this week")).toHaveTextContent("New");
    expect(within(card(/Tuned Dj/i)).getByLabelText("Updated this week")).toHaveTextContent("Updated");
    expect(within(card(/^Old Dj/i)).queryByText(/^(New|Updated)$/)).not.toBeInTheDocument();
    expect(within(card(/Older Host Dj/i)).queryByText(/^(New|Updated)$/)).not.toBeInTheDocument();
  });

  it.each<CatalogEntryKind>(["theme", "font", "show", "ad-pack", "voice-pack"])("shows the badge on a %s card too", (kind) => {
    const shelf = renderShelf(kind, [entry("fresh-thing", kind, "new")]);
    expect(within(shelf).getByLabelText("New this week")).toBeInTheDocument();
  });
});
