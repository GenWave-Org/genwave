/**
 * The suite's one `global.fetch` mock (gh-#728). Two ways to install it:
 *
 * - `installFetchMock(handlers)` — method + URL predicate → response. Any call no handler matches
 *   throws, so a spec's handler list doubles as "nothing else was called".
 * - `installRouteMap(routes, options)` — exact `"METHOD url"` keys → response, with optional
 *   `defaults` (merged under `routes`) and a `fallback` for unknown keys: a fixed response, or
 *   `"throw"` to fail loudly.
 *
 * Specs whose mock is a mutable state machine (pending, network error, cursor pages) build their own
 * `fetch` but still shape every response through `toResponse`.
 *
 * `apiGet` (a page's server-side reads) hands an absolute `BACKEND_URL`-prefixed request; browser-side
 * `*-api.ts` fetchers hand a bare relative path — a base origin lets `URL()` parse both.
 */

import { jest } from "@jest/globals";

export interface RouteResponseSpec {
  status: number;
  /** Omitted = `{}`. An explicit `null` survives (a "never aired" shape must not coalesce to `{}`). */
  body?: unknown;
  /** `text()` result; defaults to the JSON of `body`. */
  text?: string;
  /** `blob()` result; defaults to a small placeholder. */
  blob?: Blob;
  /** Reject the call as a network error instead of answering. */
  throws?: true;
}

export interface RouteHandler {
  method: string;
  match: (url: URL) => boolean;
  respond: (url: URL, init: RequestInit | undefined) => RouteResponseSpec;
}

export type FetchMock = jest.MockedFunction<typeof fetch>;

export function routeKey(method: string, url: string): string {
  return `${method.toUpperCase()} ${url}`;
}

export function toResponse(spec: RouteResponseSpec): Response {
  const body = spec.body === undefined ? {} : spec.body;
  return {
    ok: spec.status >= 200 && spec.status < 300,
    status: spec.status,
    json: jest.fn<() => Promise<unknown>>().mockResolvedValue(body),
    text: jest.fn<() => Promise<string>>().mockResolvedValue(spec.text ?? JSON.stringify(body)),
    blob: jest.fn<() => Promise<Blob>>().mockResolvedValue(spec.blob ?? new Blob(["wav-bytes"])),
    headers: new Headers({ "content-type": "application/json" }),
  } as unknown as Response;
}

function answer(spec: RouteResponseSpec): Response {
  if (spec.throws) throw new Error("Simulated network error");
  return toResponse(spec);
}

function install(fn: FetchMock): FetchMock {
  global.fetch = fn as unknown as typeof fetch;
  return fn;
}

export function installFetchMock(handlers: RouteHandler[]): FetchMock {
  return install(
    jest.fn<typeof fetch>().mockImplementation(async (input, init) => {
      const method = (init?.method ?? "GET").toUpperCase();
      const url = new URL(String(input), "http://localhost");
      const handler = handlers.find((h) => h.method === method && h.match(url));
      if (handler === undefined) {
        throw new Error(`unexpected fetch call: ${method} ${url.pathname}${url.search}`);
      }
      return answer(handler.respond(url, init));
    })
  );
}

export interface RouteMapOptions {
  defaults?: Record<string, RouteResponseSpec>;
  /** Unknown key: `"throw"`, or this response. Default `{ status: 200, body: {} }`. */
  fallback?: RouteResponseSpec | "throw";
}

export function installRouteMap(routes: Record<string, RouteResponseSpec>, options: RouteMapOptions = {}): FetchMock {
  const all = { ...options.defaults, ...routes };
  const fallback = options.fallback ?? { status: 200, body: {} };
  return install(
    jest.fn<typeof fetch>().mockImplementation(async (input, init) => {
      const key = routeKey(init?.method ?? "GET", String(input));
      const spec = all[key];
      if (spec !== undefined) return answer(spec);
      if (fallback === "throw") throw new Error(`unexpected fetch call: ${key}`);
      return answer(fallback);
    })
  );
}

/** Index of the first call with this method whose URL pathname is `pathname`, or -1. */
export function callIndex(mockFetch: FetchMock, method: string, pathname: string): number {
  return mockFetch.mock.calls.findIndex(
    ([input, init]) =>
      (init?.method ?? "GET").toUpperCase() === method.toUpperCase() &&
      new URL(String(input), "http://localhost").pathname === pathname
  );
}
