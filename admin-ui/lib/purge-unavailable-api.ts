// Client-side fetcher for POST /api/media/purge-unavailable (gh-#113) — the explicit operator
// purge of long-unavailable rows. Browser fetches go through the Next.js same-origin rewrite
// (/api/* -> api:8080), never lib/api.ts's server-only apiGet — the broadcast-api convention.
//
// The endpoint's two-phase shape drives the UI flow: a dryRun call first (the confirm dialog must
// NAME the count before anything destructive fires), then the real call on confirm. A 409 is the
// server's mount-outage tripwire — more than half the library would be deleted — surfaced as its
// own `refused` variant so callers show the explanation instead of a generic failure.

import { readErrorMessage } from "@/lib/problem-details";

export type PurgeUnavailableResult =
  | { kind: "counted"; wouldDelete: number }
  | { kind: "purged"; deleted: number }
  | { kind: "refused"; message: string; candidates?: number; libraryTotal?: number }
  | { kind: "error"; message: string };

interface PurgeUnavailableOptions {
  olderThanDays: number;
  dryRun: boolean;
  /** gh-#656 — the operator-typed count that overrides the over-half refusal. Real purges only. */
  confirmCount?: number;
}

interface RefusalBody {
  detail?: string;
  candidates?: unknown;
  libraryTotal?: unknown;
}

interface DryRunBody {
  wouldDelete?: number;
}

interface PurgeBody {
  deleted?: number;
}

/** The 409's plain-words `detail` plus its machine-readable counts (gh-#656) — never parsed from prose. */
async function readRefusal(resp: Response): Promise<PurgeUnavailableResult> {
  try {
    const body = (await resp.json()) as RefusalBody | null;
    return {
      kind: "refused",
      message:
        typeof body?.detail === "string" && body.detail !== "" ? body.detail : `Unexpected error (${resp.status})`,
      candidates: typeof body?.candidates === "number" ? body.candidates : undefined,
      libraryTotal: typeof body?.libraryTotal === "number" ? body.libraryTotal : undefined,
    };
  } catch {
    return { kind: "refused", message: `Unexpected error (${resp.status})` };
  }
}

export async function purgeUnavailable(
  options: PurgeUnavailableOptions
): Promise<PurgeUnavailableResult> {
  let resp: Response;
  try {
    resp = await fetch("/api/media/purge-unavailable", {
      method: "POST",
      headers: { "content-type": "application/json" },
      body: JSON.stringify({
        olderThanDays: options.olderThanDays,
        dryRun: options.dryRun,
        ...(options.confirmCount === undefined ? {} : { confirmCount: options.confirmCount }),
      }),
    });
  } catch {
    return { kind: "error", message: "Network error — the purge request never reached the station." };
  }

  if (resp.status === 409) {
    return await readRefusal(resp);
  }

  if (!resp.ok) {
    return { kind: "error", message: await readErrorMessage(resp) };
  }

  if (options.dryRun) {
    const body = (await resp.json()) as DryRunBody;
    return { kind: "counted", wouldDelete: body.wouldDelete ?? 0 };
  }

  const body = (await resp.json()) as PurgeBody;
  return { kind: "purged", deleted: body.deleted ?? 0 };
}
