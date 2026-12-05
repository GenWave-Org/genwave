// gh-#1139 — the owner-side warning for a script far shorter than its spot. The server refuses a
// generated draft under half its length and re-asks the writer; an owner's own script still saves,
// with this warning. The editor and the wizard check as the owner types; a saved spot's row reads the
// server's own `scriptShortfall` instead.

import { AD_SCRIPT_TAG_PATTERN } from "./ad-script-tags";

/** The server's house speaking rate (`GenWave.Ads.AdScriptValidator.CharsPerSecond`). Pinned by
 * `Gh1139_ClientFloorMirror` in GenWave.Ads.Tests. */
export const AD_CHARS_PER_SECOND = 15;

/** The least share of its spot a script should read for (`AdScriptValidator.MinimumReadRatio`). Pinned
 * the same way. */
export const AD_MINIMUM_READ_RATIO = 0.5;

/** About how long `script` takes to say, at {@link AD_CHARS_PER_SECOND}: every non-blank line, less a
 * leading `TAG:` speaker. A first guess only — the server also counts a line recorded before as long as
 * that recording took, so it can only read longer there, never shorter. */
export function estimateReadSeconds(script: string): number {
  let chars = 0;
  for (const rawLine of script.split("\n")) {
    const line = rawLine.trim();
    if (line === "") continue;
    const colonIndex = line.indexOf(":");
    const tag = colonIndex > 0 ? line.slice(0, colonIndex).trim() : "";
    chars += AD_SCRIPT_TAG_PATTERN.test(tag) ? line.slice(colonIndex + 1).trim().length : line.length;
  }
  return chars / AD_CHARS_PER_SECOND;
}

/** The warning line for a script that reads in under half its spot, or `null` when it is long enough
 * or empty. */
export function shortScriptWarning(script: string, spotSeconds: number): string | null {
  if (script.trim() === "") return null;
  const readSeconds = estimateReadSeconds(script);
  const minimumSeconds = spotSeconds * AD_MINIMUM_READ_RATIO;
  return readSeconds < minimumSeconds
    ? `${shortfallMessage(readSeconds, minimumSeconds, spotSeconds)} You can still save it.`
    : null;
}

/** The one wording for both the live check and a saved spot's row (the server's `scriptShortfall`). */
export function shortfallMessage(readSeconds: number, minimumSeconds: number, spotSeconds: number): string {
  return (
    `Reads in about ${Math.max(1, Math.round(readSeconds))}s, short for a ${spotSeconds}s spot. ` +
    `Aim for at least ${Math.ceil(minimumSeconds)}s, or the spot will sound cut off.`
  );
}
