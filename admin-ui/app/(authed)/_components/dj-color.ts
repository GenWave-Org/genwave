/**
 * The ten DJ colours (gh-#261). The wire carries a palette token name ("teal"); the host resolves
 * a `displayColor` for every DJ, and this module is the only place that turns a token into a
 * Tailwind class or a picker label. The hexes live in globals.css (`--dj-*`, with their own
 * `--dj-ink` per mode) and are contrast-proven once in __specs__/design-system-foundation.spec.ts.
 */

export type DjColorToken =
  | "red"
  | "orange"
  | "yellow"
  | "green"
  | "teal"
  | "blue"
  | "indigo"
  | "purple"
  | "pink"
  | "brown";

/** Used when a token is unknown (a card from a newer palette, say). */
export const DEFAULT_DJ_COLOR_TOKEN: DjColorToken = "blue";

// Written out as literal strings, NOT built by template-literal interpolation — Tailwind's content
// scanner only generates CSS for class names that appear whole in source text. See the comment on
// PERSONA_SWATCH_CLASSES in schedule/schedule-grid-model.ts. `text-dj-ink` rides along so a
// swatch's label always uses the fixed per-mode DJ ink, never the theme's --ink.
export const DJ_COLOR_TOKENS: Readonly<Record<DjColorToken, string>> = {
  red: "bg-dj-red text-dj-ink",
  orange: "bg-dj-orange text-dj-ink",
  yellow: "bg-dj-yellow text-dj-ink",
  green: "bg-dj-green text-dj-ink",
  teal: "bg-dj-teal text-dj-ink",
  blue: "bg-dj-blue text-dj-ink",
  indigo: "bg-dj-indigo text-dj-ink",
  purple: "bg-dj-purple text-dj-ink",
  pink: "bg-dj-pink text-dj-ink",
  brown: "bg-dj-brown text-dj-ink",
};

/** Plain-English names for a picker, in display order. */
export const DJ_COLOR_LABELS: Readonly<Record<DjColorToken, string>> = {
  red: "Red",
  orange: "Orange",
  yellow: "Yellow",
  green: "Green",
  teal: "Teal",
  blue: "Blue",
  indigo: "Indigo",
  purple: "Purple",
  pink: "Pink",
  brown: "Brown",
};

export const DJ_COLOR_ORDER: readonly DjColorToken[] = [
  "red",
  "orange",
  "yellow",
  "green",
  "teal",
  "blue",
  "indigo",
  "purple",
  "pink",
  "brown",
];

export function isDjColorToken(token: string): token is DjColorToken {
  return Object.prototype.hasOwnProperty.call(DJ_COLOR_TOKENS, token);
}

/** The swatch classes (fill + ink) for a token; an unknown or missing token gets the default. */
export function djColorClassName(token: string | null | undefined): string {
  return DJ_COLOR_TOKENS[token !== null && token !== undefined && isDjColorToken(token) ? token : DEFAULT_DJ_COLOR_TOKEN];
}

/** The picker label for a token; an unknown token is shown as the default's name. */
export function djColorLabel(token: string | null | undefined): string {
  return DJ_COLOR_LABELS[token !== null && token !== undefined && isDjColorToken(token) ? token : DEFAULT_DJ_COLOR_TOKEN];
}
