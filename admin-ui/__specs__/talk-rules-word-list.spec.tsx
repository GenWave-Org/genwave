// @jest-environment jsdom
// STORY-582 — The list is on the Talk rules page (SPEC F221.17 · PLAN T830)

import { describe, it, expect, jest, beforeEach, afterEach } from "@jest/globals";
import { render, screen, waitFor, within, fireEvent, act } from "@testing-library/react";
import "@testing-library/jest-dom/jest-globals";
import { TalkRulesClient } from "../app/(authed)/talk-rules/TalkRulesClient";
import type { TalkRuleDto } from "../lib/talk-rules-api";

const RULES: TalkRuleDto[] = [
  {
    id: "overused-words",
    name: "Overused words",
    whatItDoes: "Keeps worn-out words off the air.",
    why: "",
    example: "",
    canCover: ["dj-line"],
    switches: { "dj-line": true },
    flags7d: { "dj-line": 0 },
    broken7d: {},
  },
  {
    id: "ad-phone",
    name: "Ad phone numbers",
    whatItDoes: "Keeps phone numbers out of ads.",
    why: "",
    example: "",
    canCover: ["ad"],
    switches: { ad: true },
    flags7d: { ad: 0 },
    broken7d: {},
  },
];

interface WordList {
  entries: { entry: string; shipped: boolean }[];
  removed: string[];
}

const SHIPPED_ORDER = ["journey", "tapestry"];

const LIST: WordList = {
  entries: [
    { entry: "journey", shipped: true },
    { entry: "tapestry", shipped: true },
    { entry: "my own word", shipped: false },
  ],
  removed: [],
};

const USAGE = {
  entry: "journey",
  linesWithEntry: 47,
  linesChecked: 4476,
  djs: 9,
  examples: [{ said: "Another journey begins.", speaker: "Flip" }],
};

type FetchFn = typeof fetch;
type Handler = (url: string, method: string, body: unknown) => Response | Promise<Response>;
let fetchMock: jest.MockedFunction<FetchFn>;
const realFetch = global.fetch;

function json(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: async () => body } as unknown as Response;
}

function problem(detail: string): Response {
  return json({ title: "Validation error.", detail }, 400);
}

/** What the list GET answers unless a handler overrides it; a spec may change it to follow its own saves. */
let served: WordList = LIST;

/** Answers each request through `handler`; the list GET answers `served` unless the handler overrides it. */
function serve(handler: Handler): void {
  fetchMock.mockImplementation(async (input, init) => {
    const url = String(input);
    const method = init?.method ?? "GET";
    const body = init?.body === undefined ? undefined : (JSON.parse(String(init.body)) as unknown);
    const custom = await handler(url, method, body);
    if (custom !== undefined) return custom;
    if (url === "/api/talk-words" && method === "GET") return json(served);
    throw new Error(`Unexpected ${method} ${url}`);
  });
}

/** What the server does on a DELETE: the entry leaves the list, and a shipped one is listed as removed in shipped order. */
function deleteFrom(url: string): Response {
  const entry = decodeURIComponent(url.split("/").pop() ?? "");
  const shipped = served.entries.some((item) => item.entry === entry && item.shipped);
  const removed = shipped ? SHIPPED_ORDER.filter((name) => name === entry || served.removed.includes(name)) : served.removed;
  served = { entries: served.entries.filter((item) => item.entry !== entry), removed };
  return json(null, 204);
}

const fallthrough = (): Response => undefined as unknown as Response;

async function renderPage(): Promise<void> {
  render(<TalkRulesClient initialRules={RULES} />);
  await screen.findByRole("button", { name: "Remove journey" });
}

async function click(element: HTMLElement): Promise<void> {
  await act(async () => {
    fireEvent.click(element);
  });
}

async function typeWord(word: string): Promise<void> {
  await act(async () => {
    fireEvent.change(screen.getByLabelText("Word or phrase"), { target: { value: word } });
  });
}

function entryNames(): string[] {
  return within(screen.getByRole("list", { name: "Entries on the list" }))
    .getAllByRole("listitem")
    .map((item) => item.querySelector("span")?.textContent ?? "");
}

function removedNames(): string[] {
  return within(screen.getByRole("list", { name: "Removed entries" }))
    .getAllByRole("listitem")
    .map((item) => item.querySelector("span")?.textContent ?? "");
}

function deferred(): { promise: Promise<Response>; resolve: (value: Response) => void } {
  let resolve: (value: Response) => void = () => undefined;
  const promise = new Promise<Response>((r) => {
    resolve = r;
  });
  return { promise, resolve };
}

const alertTexts = (): (string | null)[] => screen.queryAllByRole("alert").map((alert) => alert.textContent);

/** Lets the quiet reads that follow a save land. */
async function settle(): Promise<void> {
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 30));
  });
}

function listReads(): number {
  return fetchMock.mock.calls.filter(([url, init]) => String(url) === "/api/talk-words" && (init?.method ?? "GET") === "GET").length;
}

beforeEach(() => {
  served = LIST;
  fetchMock = jest.fn<FetchFn>();
  global.fetch = fetchMock;
});

afterEach(() => {
  global.fetch = realFetch;
});

describe("Feature: The word list on the Talk rules page", () => {
  describe("Scenario: the rule's card", () => {
    beforeEach(async () => {
      serve(fallthrough);
      await renderPage();
    });

    it("shows every entry on the list", () => {
      expect(entryNames()).toEqual(["journey", "tapestry", "my own word"]);
    });

    it("shows no list on any other rule's card", () => {
      const otherCard = screen.getByRole("heading", { name: "Ad phone numbers" }).closest("li") as HTMLElement;

      expect(within(otherCard).queryByLabelText("Word or phrase")).toBeNull();
    });

    it("says each form of a word is its own entry", () => {
      expect(screen.getByText(/Each form of a word is its own entry/)).toBeInTheDocument();
    });

    it("gives each Remove button the word in its name", () => {
      expect(screen.getByRole("button", { name: "Remove my own word" })).toBeInTheDocument();
    });
  });

  describe("Scenario: the list cannot be loaded", () => {
    it("says the list could not be loaded", async () => {
      fetchMock.mockResolvedValue(json({}, 503));
      render(<TalkRulesClient initialRules={RULES} />);

      expect(await screen.findByText("Could not load the list. Reload the page to try again.")).toBeInTheDocument();
    });
  });

  describe("Scenario: checking a word that aired", () => {
    beforeEach(async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json(USAGE) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));
    });

    it("says how many lines it aired in, of how many, and by how many DJs", async () => {
      expect(await screen.findByText("Aired in 47 of 4,476 lines last week, by 9 DJs.")).toBeInTheDocument();
    });

    it("shows the example lines", async () => {
      expect(await screen.findByText("Another journey begins.")).toBeInTheDocument();
    });

    it("shows who said each example", async () => {
      expect(await screen.findByText("Flip")).toBeInTheDocument();
    });

    it("url-encodes a phrase with spaces", async () => {
      await typeWord("new year");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(fetchMock.mock.calls.map(([url]) => String(url))).toContain("/api/talk-words/usage?entry=new%20year");
    });

    it("clears the result when the typed word changes", async () => {
      await screen.findByText(/Aired in 47/);
      await typeWord("journeys");

      expect(screen.queryByText(/Aired in 47/)).toBeNull();
    });
  });

  describe("Scenario: a check that is slow", () => {
    it("never shows an older word's answer beside a newer word", async () => {
      const slow = deferred();
      serve((url) => (url.startsWith("/api/talk-words/usage") ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));
      await typeWord("tapestry");
      await act(async () => {
        slow.resolve(json(USAGE));
      });

      expect(screen.queryByText(/Aired in 47/)).toBeNull();
    });

    it("shows a busy state while it waits", async () => {
      const slow = deferred();
      serve((url) => (url.startsWith("/api/talk-words/usage") ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(screen.getByRole("button", { name: "Checking…" })).toHaveAttribute("aria-disabled", "true");
    });
  });

  describe("Scenario: checking a word nobody used", () => {
    it("says it did not air last week", async () => {
      serve((url) =>
        url.startsWith("/api/talk-words/usage")
          ? json({ entry: "zorp", linesWithEntry: 0, linesChecked: 4476, djs: 0, examples: [] })
          : fallthrough()
      );
      await renderPage();
      await typeWord("zorp");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(await screen.findByText("Did not air last week.")).toBeInTheDocument();
    });
  });

  describe("Scenario: a check that fails", () => {
    it("says the word could not be checked", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json({}, 503) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(await screen.findByRole("alert")).toHaveTextContent("Could not check that word.");
    });
  });

  describe("Scenario: adding a word", () => {
    beforeEach(async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? json({ entry: "wander", result: "added" }) : fallthrough()));
      await renderPage();
      await typeWord("  Wander ");
    });

    it("shows the new entry without a reload, as the server tidied it", async () => {
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry", "my own word", "wander"]));
    });

    it("works without a check first", async () => {
      await click(screen.getByRole("button", { name: "Add" }));

      expect(fetchMock.mock.calls.some(([, init]) => init?.method === "POST")).toBe(true);
    });

    it("clears the box once it is added", async () => {
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(screen.getByLabelText("Word or phrase")).toHaveValue(""));
    });
  });

  describe("Scenario: adding a word that is already there", () => {
    it("says so plainly", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? json({ entry: "journey", result: "already-there" }) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));

      expect(await screen.findByText("“journey” is already on the list.")).toBeInTheDocument();
    });
  });

  describe("Scenario: removing and putting back a shipped entry", () => {
    beforeEach(async () => {
      serve((url, method) => {
        if (method === "DELETE") return deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") {
          served = LIST;
          return json({ entry: "journey", result: "added" });
        }
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
    });

    it("moves a removed entry to the Removed group", async () => {
      await waitFor(() => expect(removedNames()).toEqual(["journey"]));
    });

    it("returns it to the list on Put back", async () => {
      await click(await screen.findByRole("button", { name: "Put back journey" }));

      await waitFor(() => expect(entryNames()).toContain("journey"));
    });

    it("keeps focus on the list when a Remove button goes away", async () => {
      await screen.findByText("Removed journey.");

      expect(screen.getByRole("button", { name: "Remove tapestry" })).toHaveFocus();
    });
  });

  describe("Scenario: removing an entry of the owner's own", () => {
    beforeEach(async () => {
      serve((url, method) => (method === "DELETE" ? deleteFrom(url) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove my own word" }));
    });

    it("takes it off the list", async () => {
      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry"]));
    });

    it("does not list it under Removed", async () => {
      await screen.findByText("Removed my own word.");

      expect(screen.queryByRole("list", { name: "Removed entries" })).toBeNull();
    });
  });

  describe("Scenario: removing an entry with spaces", () => {
    it("sends the delete with the entry url-encoded", async () => {
      serve((url, method) => (method === "DELETE" ? deleteFrom(url) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove my own word" }));

      expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "DELETE").map(([url]) => String(url))).toEqual([
        "/api/talk-words/my%20own%20word",
      ]);
    });
  });

  describe("Scenario: removing an entry that is already gone", () => {
    it("shows the list as the server has it", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 404);
        if (url === "/api/talk-words" && method === "GET" && ++reads > 1) {
          return json({ entries: [{ entry: "tapestry", shipped: true }], removed: [] });
        }
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      await waitFor(() => expect(entryNames()).toEqual(["tapestry"]));
    });
  });

  describe("Scenario: an entry the server refuses", () => {
    beforeEach(async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? problem("That entry is too long.") : fallthrough()));
      await renderPage();
      await typeWord("x");
      await click(screen.getByRole("button", { name: "Add" }));
    });

    it("shows the server's reason", async () => {
      expect(await screen.findByRole("alert")).toHaveTextContent("That entry is too long.");
    });

    it("leaves the list unchanged", async () => {
      await screen.findByRole("alert");

      expect(entryNames()).toEqual(["journey", "tapestry", "my own word"]);
    });
  });

  describe("Scenario: a save that fails", () => {
    beforeEach(async () => {
      serve((_url, method) => (method === "DELETE" ? json({}, 500) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
    });

    it("puts the list back to how it was", async () => {
      await screen.findByRole("alert");

      expect(entryNames()).toEqual(["journey", "tapestry", "my own word"]);
    });

    it("says the entry was not removed and to try again", async () => {
      expect(await screen.findByRole("alert")).toHaveTextContent("“journey” was not removed. Try again.");
    });
  });

  describe("Scenario: two quick changes", () => {
    it("lets one failure leave the other's success in place", async () => {
      const first = deferred();
      const second = deferred();
      serve((url, method) => {
        if (method !== "DELETE") return fallthrough();
        return url.endsWith("/journey") ? first.promise : second.promise;
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await act(async () => {
        second.resolve(deleteFrom("/api/talk-words/tapestry"));
      });
      await act(async () => {
        first.resolve(json({}, 500));
      });

      await waitFor(() => expect(entryNames()).toEqual(["journey", "my own word"]));
    });
  });

  describe("Scenario: the list is read while a change lands", () => {
    it("never lets an older read hide a newer add", async () => {
      const slow = deferred();
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 404);
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "wander", result: "added" });
        if (url === "/api/talk-words" && method === "GET" && ++reads === 2) return slow.promise;
        return fallthrough();
      });
      await renderPage();
      served = { entries: [...LIST.entries, { entry: "wander", shipped: false }], removed: [] };
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await act(async () => {
        slow.resolve(json(LIST));
      });

      await waitFor(() => expect(entryNames()).toContain("wander"));
    });

    it("keeps an add that was saved while the first read was still out", async () => {
      const slow = deferred();
      let reads = 0;
      serve((url, method) => {
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "wander", result: "added" });
        if (url === "/api/talk-words" && method === "GET" && ++reads === 1) return slow.promise;
        return fallthrough();
      });
      render(<TalkRulesClient initialRules={RULES} />);
      served = { entries: [...LIST.entries, { entry: "wander", shipped: false }], removed: [] };
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await act(async () => {
        slow.resolve(json(LIST));
      });

      await waitFor(() => expect(entryNames()).toContain("wander"));
    });

    it("reads the list again when an add is saved after the list could not be loaded", async () => {
      let reads = 0;
      serve((url, method) => {
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "wander", result: "added" });
        if (url === "/api/talk-words" && method === "GET" && ++reads === 1) return json({}, 503);
        return fallthrough();
      });
      render(<TalkRulesClient initialRules={RULES} />);
      await screen.findByText("Could not load the list. Reload the page to try again.");
      served = { entries: [{ entry: "wander", shipped: false }], removed: [] };
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(entryNames()).toEqual(["wander"]));
    });
  });

  describe("Scenario: typing while an add is saved", () => {
    it("keeps newer typing when the add finishes", async () => {
      const slow = deferred();
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await typeWord("meander");
      await act(async () => {
        slow.resolve(json({ entry: "wander", result: "added" }));
      });

      expect(screen.getByLabelText("Word or phrase")).toHaveValue("meander");
    });

    it("drops a check started during the add once the box is cleared", async () => {
      const slowPost = deferred();
      const slowCheck = deferred();
      serve((url, method) => {
        if (url === "/api/talk-words" && method === "POST") return slowPost.promise;
        return url.startsWith("/api/talk-words/usage") ? slowCheck.promise : fallthrough();
      });
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await click(screen.getByRole("button", { name: "Check" }));
      await act(async () => {
        slowPost.resolve(json({ entry: "wander", result: "added" }));
      });
      await act(async () => {
        slowCheck.resolve(json(USAGE));
      });

      expect(screen.queryByText(/Aired in 47/)).toBeNull();
    });

    it("drops a pending check when Add is pressed", async () => {
      const slowCheck = deferred();
      serve((url, method) => {
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "journey", result: "already-there" });
        return url.startsWith("/api/talk-words/usage") ? slowCheck.promise : fallthrough();
      });
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));
      await click(screen.getByRole("button", { name: "Add" }));
      await act(async () => {
        slowCheck.resolve(json(USAGE));
      });

      expect(screen.queryByText(/Aired in 47/)).toBeNull();
    });
  });

  describe("Scenario: a check for a word that was changed", () => {
    it("never shows an answer when the word was changed and changed back", async () => {
      const slow = deferred();
      serve((url) => (url.startsWith("/api/talk-words/usage") ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));
      await typeWord("tapestry");
      await typeWord("journey");
      await act(async () => {
        slow.resolve(json(USAGE));
      });

      expect(screen.queryByText(/Aired in 47/)).toBeNull();
    });

    it("keeps a newer check busy when an older check fails", async () => {
      const older = deferred();
      const newer = deferred();
      serve((url) => {
        if (!url.startsWith("/api/talk-words/usage")) return fallthrough();
        return url.endsWith("=journey") ? older.promise : newer.promise;
      });
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));
      await typeWord("tapestry");
      await click(screen.getByRole("button", { name: "Check" }));
      await act(async () => {
        older.resolve(json({}, 503));
      });

      expect(screen.getByRole("button", { name: "Checking…" })).toBeInTheDocument();
    });
  });

  describe("Scenario: messages follow the typed word", () => {
    it("hides a refusal when the typed word changes", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? problem("That entry is too long.") : fallthrough()));
      await renderPage();
      await typeWord("x");
      await click(screen.getByRole("button", { name: "Add" }));
      await screen.findByRole("alert");
      await typeWord("y");

      expect(screen.queryByRole("alert")).toBeNull();
    });

    it("never shows an older word's refusal beside a newer word", async () => {
      const slow = deferred();
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("x");
      await click(screen.getByRole("button", { name: "Add" }));
      await typeWord("y");
      await act(async () => {
        slow.resolve(problem("That entry is too long."));
      });

      expect(screen.queryByRole("alert")).toBeNull();
    });

    it("never shows an older word's already-there notice beside a newer word", async () => {
      const slow = deferred();
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));
      await typeWord("tapestry");
      await act(async () => {
        slow.resolve(json({ entry: "journey", result: "already-there" }));
      });

      expect(screen.queryByText(/already on the list/)).toBeNull();
    });
  });

  describe("Scenario: where focus goes", () => {
    it("leaves focus where the owner moved it while a Remove was saved", async () => {
      const slow = deferred();
      serve((_url, method) => (method === "DELETE" ? slow.promise : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      screen.getByLabelText("Word or phrase").focus();
      await act(async () => {
        slow.resolve(deleteFrom("/api/talk-words/journey"));
      });

      expect(screen.getByLabelText("Word or phrase")).toHaveFocus();
    });

    it("lands on the next Remove button after an entry that was already gone", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 404);
        if (url === "/api/talk-words" && method === "GET" && ++reads > 1) {
          return json({ entries: [{ entry: "tapestry", shipped: true }], removed: [] });
        }
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      await waitFor(() => expect(screen.getByRole("button", { name: "Remove tapestry" })).toHaveFocus());
    });

    it("lands on the next Put back button after one is put back", async () => {
      served = { entries: [{ entry: "my own word", shipped: false }], removed: ["journey", "tapestry"] };
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? json({ entry: "journey", result: "added" }) : fallthrough()));
      render(<TalkRulesClient initialRules={RULES} />);
      await click(await screen.findByRole("button", { name: "Put back journey" }));

      await waitFor(() => expect(screen.getByRole("button", { name: "Put back tapestry" })).toHaveFocus());
    });
  });

  describe("Scenario: a busy button", () => {
    it("keeps Check focusable while it works", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? deferred().promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(screen.getByRole("button", { name: "Checking…" })).not.toBeDisabled();
    });

    it("keeps Add focusable while it works", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? deferred().promise : fallthrough()));
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));

      expect(screen.getByRole("button", { name: "Adding…" })).not.toBeDisabled();
    });

    it("keeps a Remove button focusable while it works", async () => {
      serve((_url, method) => (method === "DELETE" ? deferred().promise : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      expect(screen.getByRole("button", { name: "Remove journey" })).not.toBeDisabled();
    });

    it("marks a Remove button busy while it works", async () => {
      serve((_url, method) => (method === "DELETE" ? deferred().promise : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      expect(screen.getByRole("button", { name: "Remove journey" })).toHaveAttribute("aria-disabled", "true");
    });

    it("sends nothing on a second click of a busy Remove button", async () => {
      serve((_url, method) => (method === "DELETE" ? deferred().promise : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove journey" }));

      expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "DELETE")).toHaveLength(1);
    });

    it("sends nothing on a second click of a busy Check button", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? deferred().promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));
      await click(screen.getByRole("button", { name: "Checking…" }));

      expect(fetchMock.mock.calls.filter(([url]) => String(url).startsWith("/api/talk-words/usage"))).toHaveLength(1);
    });

    it("sends nothing on a second click of a busy Add button", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? deferred().promise : fallthrough()));
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await click(screen.getByRole("button", { name: "Adding…" }));

      expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "POST")).toHaveLength(1);
    });

    it("sends nothing from Add when the box is empty", async () => {
      serve(fallthrough);
      await renderPage();
      await click(screen.getByRole("button", { name: "Add" }));

      expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "POST")).toHaveLength(0);
    });
  });

  describe("Scenario: two changes that both save", () => {
    it("shows both once they have saved", async () => {
      const first = deferred();
      const second = deferred();
      serve((url, method) => {
        if (method !== "DELETE") return fallthrough();
        return url.endsWith("/journey") ? first.promise : second.promise;
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await act(async () => {
        first.resolve(deleteFrom("/api/talk-words/journey"));
      });
      await act(async () => {
        second.resolve(deleteFrom("/api/talk-words/tapestry"));
      });

      await waitFor(() => expect(entryNames()).toEqual(["my own word"]));
    });
  });

  describe("Scenario: putting an entry back", () => {
    it("shows the entries in the server's order", async () => {
      serve((url, method) => {
        if (method === "DELETE") return deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") {
          served = LIST;
          return json({ entry: "journey", result: "added" });
        }
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(await screen.findByRole("button", { name: "Put back journey" }));

      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry", "my own word"]));
    });

    it("keeps the entry shown when reading the list again fails", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "journey", result: "added" });
        if (url === "/api/talk-words" && method === "GET" && ++reads > 1) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(await screen.findByRole("button", { name: "Put back journey" }));

      await waitFor(() => expect(entryNames()).toContain("journey"));
    });

    it("lists it under Removed again when it is removed a second time", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "journey", result: "added" });
        if (url === "/api/talk-words" && method === "GET" && ++reads > 1) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(await screen.findByRole("button", { name: "Put back journey" }));
      await click(await screen.findByRole("button", { name: "Remove journey" }));

      await waitFor(() => expect(removedNames()).toEqual(["journey"]));
    });
  });

  describe("Scenario: adding an entry of the owner's own", () => {
    it("puts it in alphabetical order after the shipped entries", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? json({ entry: "apple", result: "added" }) : fallthrough()));
      await renderPage();
      await typeWord("apple");
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry", "apple", "my own word"]));
    });
  });

  describe("Scenario: the count line", () => {
    it("says 1 DJ for a single DJ", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json({ ...USAGE, djs: 1 }) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(await screen.findByText("Aired in 47 of 4,476 lines last week, by 1 DJ.")).toBeInTheDocument();
    });

    it("says 1 line when one line was checked", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json({ ...USAGE, linesWithEntry: 1, linesChecked: 1 }) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(await screen.findByText("Aired in 1 of 1 line last week, by 9 DJs.")).toBeInTheDocument();
    });
  });

  describe("Scenario: pressing Enter in the box", () => {
    it("checks the word", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json(USAGE) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await act(async () => {
        fireEvent.keyDown(screen.getByLabelText("Word or phrase"), { key: "Enter" });
      });

      expect(await screen.findByText("Aired in 47 of 4,476 lines last week, by 9 DJs.")).toBeInTheDocument();
    });

    it("does not add the word", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json(USAGE) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await act(async () => {
        fireEvent.keyDown(screen.getByLabelText("Word or phrase"), { key: "Enter" });
      });

      expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "POST")).toHaveLength(0);
    });
  });

  describe("Scenario: saying what happened", () => {
    it("starts with an empty status line", async () => {
      serve(fallthrough);
      await renderPage();

      expect(screen.getByRole("status")).toBeEmptyDOMElement();
    });

    it("says an entry was added", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? json({ entry: "wander", result: "added" }) : fallthrough()));
      await renderPage();
      await typeWord("Wander");
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent("Added wander."));
    });

    it("says an entry was removed", async () => {
      serve((url, method) => (method === "DELETE" ? deleteFrom(url) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent("Removed journey."));
    });

    it("says an entry was put back", async () => {
      serve((url, method) => {
        if (method === "DELETE") return deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "journey", result: "added" });
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(await screen.findByRole("button", { name: "Put back journey" }));

      await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent("Put back journey."));
    });
  });

  describe("Scenario: a failed change stays visible", () => {
    function failJourney(): void {
      serve((url, method) => {
        if (method === "DELETE") return url.endsWith("/journey") ? json({}, 500) : deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "wander", result: "added" });
        return fallthrough();
      });
    }

    it("names the entry that was not removed", async () => {
      failJourney();
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      expect(await screen.findByRole("alert")).toHaveTextContent("“journey” was not removed.");
    });

    it("keeps the error when another entry is removed", async () => {
      failJourney();
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await screen.findByText("Removed tapestry.");

      expect(screen.getByRole("alert")).toHaveTextContent("journey");
    });

    it("keeps the error when a word is added", async () => {
      failJourney();
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await screen.findByText("Added wander.");

      expect(screen.getByRole("alert")).toHaveTextContent("journey");
    });

    it("keeps the error while the owner types", async () => {
      failJourney();
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await screen.findByRole("alert");
      await typeWord("wander");

      expect(screen.getByRole("alert")).toHaveTextContent("journey");
    });

    it("clears the error once the same entry is removed", async () => {
      let tries = 0;
      serve((url, method) => (method === "DELETE" ? (++tries === 1 ? json({}, 500) : deleteFrom(url)) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await screen.findByRole("alert");
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await screen.findByText("Removed journey.");

      expect(screen.queryByRole("alert")).toBeNull();
    });

    it("shows both errors when two changes fail", async () => {
      serve((_url, method) => (method === "DELETE" ? json({}, 500) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await screen.findByText(/“tapestry” was not removed/);

      expect(screen.getAllByRole("alert")).toHaveLength(2);
    });

    it("says the list could not be read when an entry that was already gone cannot be read again", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 404);
        if (url === "/api/talk-words" && method === "GET" && ++reads > 1) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));

      expect(await screen.findByRole("alert")).toHaveTextContent("Could not load the list.");
    });
  });

  describe("Scenario: a read that started before a Remove", () => {
    it("never brings the removed entry back", async () => {
      const slow = deferred();
      served = { entries: [...LIST.entries], removed: ["tapestry"] };
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return deleteFrom(url);
        if (url === "/api/talk-words" && method === "POST") {
          served = LIST;
          return json({ entry: "tapestry", result: "added" });
        }
        if (url === "/api/talk-words" && method === "GET" && ++reads === 2) return slow.promise;
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Put back tapestry" }));
      await click(screen.getByRole("button", { name: "Remove my own word" }));
      await act(async () => {
        slow.resolve(json({ entries: [...LIST.entries], removed: [] }));
      });

      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry"]));
    });
  });

  describe("Scenario: removing shipped entries", () => {
    it("lists the Removed group in the server's order", async () => {
      serve((url, method) => (method === "DELETE" ? deleteFrom(url) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await screen.findByText("Removed journey.");

      await waitFor(() => expect(removedNames()).toEqual(["journey", "tapestry"]));
    });
  });

  describe("Scenario: a Put back button that is busy", () => {
    beforeEach(async () => {
      served = { entries: [{ entry: "my own word", shipped: false }], removed: ["journey", "tapestry"] };
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? deferred().promise : fallthrough()));
      render(<TalkRulesClient initialRules={RULES} />);
      await click(await screen.findByRole("button", { name: "Put back journey" }));
    });

    it("stays focusable while it works", () => {
      expect(screen.getByRole("button", { name: "Put back journey" })).not.toBeDisabled();
    });

    it("is marked busy while it works", () => {
      expect(screen.getByRole("button", { name: "Put back journey" })).toHaveAttribute("aria-disabled", "true");
    });

    it("sends nothing on a second click", async () => {
      await click(screen.getByRole("button", { name: "Put back journey" }));

      expect(fetchMock.mock.calls.filter(([, init]) => init?.method === "POST")).toHaveLength(1);
    });
  });

  describe("Scenario: an entry that is already there while the list could not be loaded", () => {
    it("reads the list again", async () => {
      let reads = 0;
      serve((url, method) => {
        if (url === "/api/talk-words" && method === "POST") return json({ entry: "journey", result: "already-there" });
        if (url === "/api/talk-words" && method === "GET" && ++reads === 1) return json({}, 503);
        return fallthrough();
      });
      render(<TalkRulesClient initialRules={RULES} />);
      await screen.findByText("Could not load the list. Reload the page to try again.");
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry", "my own word"]));
    });
  });

  describe("Scenario: the status line and busy buttons in the page", () => {
    it("never hides the status line, so screen readers always have it", async () => {
      serve(fallthrough);
      await renderPage();

      expect(screen.getByRole("status").className).not.toMatch(/hidden/);
    });

    it("lets a click reach a busy button, so a double click keeps focus on it", async () => {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? deferred().promise : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Check" }));

      expect(screen.getByRole("button", { name: "Checking…" }).className).not.toMatch(/aria-disabled:pointer-events-none/);
    });
  });

  describe("Scenario: an error stays only while it is true", () => {
    it("drops a not-removed error once a read shows the entry gone", async () => {
      serve((url, method) => {
        if (method !== "DELETE") return fallthrough();
        if (url.endsWith("/journey")) {
          deleteFrom(url);
          return json({}, 502);
        }
        return deleteFrom(url);
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("drops the load error once a later read lands", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") {
          if (reads === 2) deleteFrom(url);
          return json({}, 404);
        }
        if (url === "/api/talk-words" && ++reads === 2) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("drops the load error when another entry's reload lands", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return url.endsWith("/journey") ? (deleteFrom(url), json({}, 404)) : deleteFrom(url);
        if (url === "/api/talk-words" && ++reads === 2) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("keeps a not-put-back error while the read still shows the entry removed", async () => {
      served = { entries: [{ entry: "tapestry", shipped: true }], removed: ["journey"] };
      serve((url, method) => {
        if (method === "POST") return json({}, 503);
        return method === "DELETE" ? deleteFrom(url) : fallthrough();
      });
      render(<TalkRulesClient initialRules={RULES} />);
      await click(await screen.findByRole("button", { name: "Put back journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual(["“journey” was not put back. Try again."]);
    });

    it("drops a not-put-back error once a read shows the entry on the list", async () => {
      served = { entries: [{ entry: "tapestry", shipped: true }], removed: ["journey"] };
      serve((url, method) => {
        if (method === "POST") {
          served = { entries: [{ entry: "journey", shipped: true }, ...served.entries], removed: [] };
          return json({}, 502);
        }
        return method === "DELETE" ? deleteFrom(url) : fallthrough();
      });
      render(<TalkRulesClient initialRules={RULES} />);
      await click(await screen.findByRole("button", { name: "Put back journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("drops a not-added error once a read shows the word on the list", async () => {
      serve((url, method) => {
        if (method === "POST") {
          served = { entries: [...LIST.entries, { entry: "wander", shipped: false }], removed: [] };
          return json({}, 502);
        }
        return method === "DELETE" ? deleteFrom(url) : fallthrough();
      });
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("keeps a not-added error while the read does not show the word", async () => {
      serve((url, method) => {
        if (method === "POST") return json({}, 502);
        return method === "DELETE" ? deleteFrom(url) : fallthrough();
      });
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual(["“wander” was not added. Try again."]);
    });

    it("drops a not-removed error when the server says the entry is already gone, even if the list cannot be read", async () => {
      let tries = 0;
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return ++tries === 1 ? json({}, 502) : json({}, 404);
        if (url === "/api/talk-words" && ++reads > 1) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(alertTexts()).toEqual(["Could not load the list. Reload the page to try again."]);
    });

    it("shows one error when the same entry fails twice", async () => {
      serve((_url, method) => (method === "DELETE" ? json({}, 500) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(alertTexts()).toEqual(["“journey” was not removed. Try again."]);
    });

    it("shows one load error when two entries cannot be read again", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 404);
        if (url === "/api/talk-words" && ++reads > 1) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual(["Could not load the list. Reload the page to try again."]);
    });
  });

  describe("Scenario: an add that was saved but whose answer was lost", () => {
    it("shows the entry when adding it again says it is already there", async () => {
      let posts = 0;
      serve((url, method) => {
        if (method !== "POST") return fallthrough();
        if (++posts === 1) {
          served = { entries: [...LIST.entries, { entry: "wander", shipped: false }], removed: [] };
          return json({}, 502);
        }
        return json({ entry: "wander", result: "already-there" });
      });
      await renderPage();
      await typeWord("wander");
      await click(screen.getByRole("button", { name: "Add" }));
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(entryNames()).toEqual(["journey", "tapestry", "my own word", "wander"]));
    });
  });

  describe("Scenario: typing and adding", () => {
    it("clears the status line when the typed word changes", async () => {
      serve((url, method) => (method === "POST" ? json({ entry: "journey", result: "already-there" }) : fallthrough()));
      await renderPage();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));
      await screen.findByText("“journey” is already on the list.");
      await typeWord("journe");

      expect(screen.getByRole("status")).toBeEmptyDOMElement();
    });

    it("reads the server's order when a removed shipped word is added through the box", async () => {
      served = { entries: [{ entry: "my own word", shipped: false }], removed: ["journey", "tapestry"] };
      serve((url, method) => {
        if (method !== "POST") return fallthrough();
        served = { entries: [{ entry: "tapestry", shipped: true }, { entry: "my own word", shipped: false }], removed: ["journey"] };
        return json({ entry: "tapestry", result: "added" });
      });
      render(<TalkRulesClient initialRules={RULES} />);
      await screen.findByRole("button", { name: "Remove my own word" });
      await typeWord("tapestry");
      await click(screen.getByRole("button", { name: "Add" }));

      await waitFor(() => expect(entryNames()).toEqual(["tapestry", "my own word"]));
    });
  });

  describe("Scenario: a failed add stays until it is no longer true", () => {
    const failPost = (): void => serve((url, method) => (url === "/api/talk-words" && method === "POST" ? json({}, 502) : fallthrough()));

    async function tryAdd(word: string): Promise<void> {
      await typeWord(word);
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
    }

    it("says the word was not added and to try again", async () => {
      failPost();
      await renderPage();
      await tryAdd("velvet");

      expect(alertTexts()).toEqual(["“velvet” was not added. Try again."]);
    });

    it("stays while the owner types on", async () => {
      failPost();
      await renderPage();
      await tryAdd("velvet");
      await typeWord("meander");

      expect(alertTexts()).toEqual(["“velvet” was not added. Try again."]);
    });

    it("shows even when the owner has already started the next word", async () => {
      const slow = deferred();
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? slow.promise : fallthrough()));
      await renderPage();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await typeWord("meander");
      await act(async () => {
        slow.resolve(json({}, 502));
      });

      expect(alertTexts()).toEqual(["“velvet” was not added. Try again."]);
    });

    it("shows both when two adds fail", async () => {
      failPost();
      await renderPage();
      await tryAdd("velvet");
      await tryAdd("meander");

      expect(alertTexts()).toEqual(["“velvet” was not added. Try again.", "“meander” was not added. Try again."]);
    });

    it("shows one error when the same word fails twice", async () => {
      failPost();
      await renderPage();
      await tryAdd("velvet");
      await tryAdd("Velvet");

      expect(alertTexts()).toEqual(["“Velvet” was not added. Try again."]);
    });

    it("goes when that word is added", async () => {
      let posts = 0;
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        return ++posts === 1 ? json({}, 502) : json({ entry: "velvet", result: "added" });
      });
      await renderPage();
      await tryAdd("velvet");
      await tryAdd("velvet");

      expect(alertTexts()).toEqual([]);
    });

    it("goes when a read shows the word as the server tidied it", async () => {
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        served = { entries: [...LIST.entries, { entry: "wander", shipped: false }], removed: [] };
        return json({}, 502);
      });
      await renderPage();
      await tryAdd("Wander!");

      expect(alertTexts()).toEqual([]);
    });

    it("stays when a read shows only a different word", async () => {
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        served = { entries: [...LIST.entries, { entry: "wanderer", shipped: false }], removed: [] };
        return json({}, 502);
      });
      await renderPage();
      await tryAdd("wander");

      expect(alertTexts()).toEqual(["“wander” was not added. Try again."]);
    });

    it("keeps a refusal as the box's own error, cleared by typing", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? problem("That entry is too long.") : fallthrough()));
      await renderPage();
      await tryAdd("x");
      await typeWord("y");

      expect(alertTexts()).toEqual([]);
    });

    it("does not read the list again after a refusal", async () => {
      serve((url, method) => (url === "/api/talk-words" && method === "POST" ? problem("That entry is too long.") : fallthrough()));
      await renderPage();
      await tryAdd("x");

      expect(listReads()).toBe(1);
    });
  });

  describe("Scenario: a failed save reads the list again", () => {
    it("reads the list once more, and only once", async () => {
      serve((_url, method) => (method === "DELETE" ? json({}, 500) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(listReads()).toBe(2);
    });

    it("says nothing more when that read fails", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 500);
        if (url === "/api/talk-words" && ++reads > 1) return json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(alertTexts()).toEqual(["“journey” was not removed. Try again."]);
    });

    it("clears a not-put-back error whose answer was lost", async () => {
      served = { entries: [{ entry: "tapestry", shipped: true }], removed: ["journey"] };
      serve((url, method) => {
        if (method !== "POST") return fallthrough();
        served = { entries: [{ entry: "journey", shipped: true }, ...served.entries], removed: [] };
        return json({}, 502);
      });
      render(<TalkRulesClient initialRules={RULES} />);
      await click(await screen.findByRole("button", { name: "Put back journey" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("leaves the typed text alone", async () => {
      serve((_url, method) => (method === "DELETE" ? json({}, 500) : fallthrough()));
      await renderPage();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(screen.getByLabelText("Word or phrase")).toHaveValue("velvet");
    });

    it("does not read the list again after a refusal to remove", async () => {
      serve((_url, method) => (method === "DELETE" ? problem("That entry cannot be removed.") : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(listReads()).toBe(1);
    });
  });

  describe("Scenario: errors are only cleared by what disproves them", () => {
    it("clears a failure when a save for the same entry succeeds, with no read to do it", async () => {
      let tries = 0;
      serve((url, method) => (method === "DELETE" ? (++tries === 1 ? json({}, 500) : deleteFrom(url)) : fallthrough()));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove my own word" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove my own word" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("lets a read that was replaced leave errors alone", async () => {
      const slow = deferred();
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 500);
        if (url === "/api/talk-words" && ++reads === 2) return slow.promise;
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();
      await act(async () => {
        slow.resolve(json({ entries: [{ entry: "my own word", shipped: false }], removed: [] }));
      });
      await settle();

      expect(alertTexts()).toHaveLength(2);
    });

    it("clears only its own entry's error when the server says an entry is already gone", async () => {
      let journeyTries = 0;
      serve((url, method) => {
        if (method !== "DELETE") return fallthrough();
        if (!url.endsWith("/journey")) return json({}, 500);
        return ++journeyTries === 1 ? json({}, 500) : json({}, 404);
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();

      expect(alertTexts()).toEqual(["“tapestry” was not removed. Try again."]);
    });
  });

  describe("Scenario: a checked word that is already listed", () => {
    async function check(word: string, usage: unknown): Promise<void> {
      serve((url) => (url.startsWith("/api/talk-words/usage") ? json(usage) : fallthrough()));
      await renderPage();
      await typeWord(word);
      await click(screen.getByRole("button", { name: "Check" }));
      await screen.findByText(/Aired in|Did not air/);
    }

    it("says so after the count", async () => {
      await check("journey", USAGE);

      expect(screen.getByText("Already on the list.")).toBeInTheDocument();
    });

    it("compares the entry the server tidied", async () => {
      await check("My Own Word!", { ...USAGE, entry: "my own word" });

      expect(screen.getByText("Already on the list.")).toBeInTheDocument();
    });

    it("says nothing for a word that is not listed", async () => {
      await check("zorp", { ...USAGE, entry: "zorp" });

      expect(screen.queryByText("Already on the list.")).toBeNull();
    });

    it("goes when the word is removed", async () => {
      await check("journey", USAGE);
      serve((url, method) => (method === "DELETE" ? deleteFrom(url) : url.startsWith("/api/talk-words/usage") ? json(USAGE) : fallthrough()));
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await screen.findByText("Removed journey.");

      expect(screen.queryByText("Already on the list.")).toBeNull();
    });
  });

  describe("Scenario: an already-there answer", () => {
    const alreadyThereAfterFailure = (entry: string): void => {
      let posts = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 500);
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        return ++posts === 1 ? json({}, 502) : json({ entry, result: "already-there" });
      });
    };

    it("clears that word's not-added error", async () => {
      alreadyThereAfterFailure("velvet");
      await renderPage();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("clears that word's not-put-back error", async () => {
      served = { entries: [{ entry: "tapestry", shipped: true }], removed: ["journey"] };
      alreadyThereAfterFailure("journey");
      render(<TalkRulesClient initialRules={RULES} />);
      await click(await screen.findByRole("button", { name: "Put back journey" }));
      await settle();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("keeps that word's not-removed error", async () => {
      serve((url, method) => {
        if (method === "DELETE") return json({}, 500);
        return url === "/api/talk-words" && method === "POST" ? json({ entry: "journey", result: "already-there" }) : fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual(["“journey” was not removed. Try again."]);
    });
  });

  describe("Scenario: a refused retry of a failed add", () => {
    it("shows only the refusal for that word", async () => {
      let posts = 0;
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        return ++posts === 1 ? json({}, 502) : problem("That entry is too long.");
      });
      await renderPage();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual(["“velvet” was not added. That entry is too long."]);
    });

    it("drops the old error even when the owner has typed on", async () => {
      const slow = deferred();
      let posts = 0;
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        return ++posts === 1 ? json({}, 502) : slow.promise;
      });
      await renderPage();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
      await click(screen.getByRole("button", { name: "Add" }));
      await typeWord("meander");
      await act(async () => {
        slow.resolve(problem("That entry is too long."));
      });

      expect(alertTexts()).toEqual([]);
    });

    it("drops the old error when the retry differs only in case", async () => {
      let posts = 0;
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        return ++posts === 1 ? json({}, 502) : problem("That entry is too long.");
      });
      await renderPage();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();
      await typeWord("Velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual(["“Velvet” was not added. That entry is too long."]);
    });

    it("keeps a not-removed error for the same word", async () => {
      serve((url, method) => {
        if (method === "DELETE") return json({}, 500);
        return url === "/api/talk-words" && method === "POST" ? problem("That entry is too long.") : fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await typeWord("journey");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toContain("“journey” was not removed. Try again.");
    });
  });

  describe("Scenario: focus after a save whose answer was lost", () => {
    it("lands on the next Remove button when the row went away", async () => {
      serve((url, method) => (method === "DELETE" ? (deleteFrom(url), json({}, 500)) : fallthrough()));
      await renderPage();
      const button = screen.getByRole("button", { name: "Remove journey" });
      button.focus();
      await click(button);
      await settle();

      expect(screen.getByRole("button", { name: "Remove tapestry" })).toHaveFocus();
    });

    it("lands on the next Put back button when the row went away", async () => {
      served = { entries: [{ entry: "my own word", shipped: false }], removed: ["journey", "tapestry"] };
      serve((_url, method) => {
        if (method !== "POST") return fallthrough();
        served = { entries: [{ entry: "journey", shipped: true }, ...served.entries], removed: ["tapestry"] };
        return json({}, 502);
      });
      render(<TalkRulesClient initialRules={RULES} />);
      const button = await screen.findByRole("button", { name: "Put back journey" });
      button.focus();
      await click(button);
      await settle();

      expect(screen.getByRole("button", { name: "Put back tapestry" })).toHaveFocus();
    });

    it("stays on the button when its row is still there", async () => {
      serve((_url, method) => {
        if (method !== "DELETE") return fallthrough();
        served = { entries: [LIST.entries[1] ?? LIST.entries[0], LIST.entries[0], LIST.entries[2]].filter((item) => item !== undefined), removed: [] };
        return json({}, 500);
      });
      await renderPage();
      const button = screen.getByRole("button", { name: "Remove journey" });
      button.focus();
      await click(button);
      await settle();

      expect(screen.getByRole("button", { name: "Remove journey" })).toHaveFocus();
    });

    it("stays in the box when the owner has moved on", async () => {
      const slow = deferred();
      serve((_url, method) => (method === "DELETE" ? slow.promise : fallthrough()));
      await renderPage();
      const button = screen.getByRole("button", { name: "Remove journey" });
      button.focus();
      await click(button);
      screen.getByLabelText("Word or phrase").focus();
      await act(async () => {
        deleteFrom("/api/talk-words/journey");
        slow.resolve(json({}, 500));
      });
      await settle();

      expect(screen.getByLabelText("Word or phrase")).toHaveFocus();
    });
  });

  describe("Scenario: a read that replaces a pending one", () => {
    /** Remove journey answers 404 (it is gone) and its read is slow; every later read answers `later`. */
    function slowReadAfterJourneyGone(slow: { promise: Promise<Response> }, later: () => Response | undefined): void {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") {
          if (!url.endsWith("/journey")) return json({}, 500);
          served = { entries: LIST.entries.filter((item) => item.entry !== "journey"), removed: [] };
          return json({}, 404);
        }
        if (url === "/api/talk-words" && method === "POST") return json({}, 502);
        if (url === "/api/talk-words" && method === "GET" && ++reads === 2) return slow.promise;
        return reads > 2 ? (later() ?? fallthrough()) : fallthrough();
      });
    }

    it("keeps the request to announce a failed read", async () => {
      slowReadAfterJourneyGone(deferred(), () => json({}, 503));
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toContain("Could not load the list. Reload the page to try again.");
    });

    it("keeps the pending focus request when the new one has none", async () => {
      slowReadAfterJourneyGone(deferred(), () => undefined);
      await renderPage();
      const button = screen.getByRole("button", { name: "Remove journey" });
      button.focus();
      await click(button);
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(screen.getByRole("button", { name: "Remove tapestry" })).toHaveFocus();
    });

    it("does not carry an announce request into a later read", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return url.endsWith("/journey") ? json({}, 404) : json({}, 500);
        if (url === "/api/talk-words" && method === "GET" && ++reads > 1) return reads === 2 ? json(served) : json({}, 503);
        return fallthrough();
      });
      await renderPage();
      await click(screen.getByRole("button", { name: "Remove journey" }));
      await settle();
      await click(screen.getByRole("button", { name: "Remove tapestry" }));
      await settle();

      expect(alertTexts()).toEqual(["“tapestry” was not removed. Try again."]);
    });

    it("does not carry a failed read's focus request into a later read", async () => {
      let reads = 0;
      serve((url, method) => {
        if (method === "DELETE") return json({}, 404);
        if (url === "/api/talk-words" && method === "POST") return json({}, 502);
        if (url === "/api/talk-words" && method === "GET" && ++reads === 2) return json({}, 503);
        if (reads > 2) return json({ entries: LIST.entries.slice(1), removed: [] });
        return fallthrough();
      });
      await renderPage();
      const button = screen.getByRole("button", { name: "Remove journey" });
      button.focus();
      await click(button);
      await settle();
      await typeWord("velvet");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(document.body).toHaveFocus();
    });
  });

  describe("Scenario: typed text and stored entries", () => {
    const storedAfterFailedAdd = (entry: string): void =>
      serve((url, method) => {
        if (url !== "/api/talk-words" || method !== "POST") return fallthrough();
        served = { entries: [...LIST.entries, { entry, shipped: false }], removed: [] };
        return json({}, 502);
      });

    it("clears a not-added error when the stored entry drops a possessive and a curly apostrophe", async () => {
      storedAfterFailedAdd("abba");
      await renderPage();
      await typeWord("ABBA’s");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });

    it("treats a superscript digit as a break, as the server does", async () => {
      storedAfterFailedAdd("abc");
      await renderPage();
      await typeWord("abc²");
      await click(screen.getByRole("button", { name: "Add" }));
      await settle();

      expect(alertTexts()).toEqual([]);
    });
  });
});
