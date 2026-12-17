// Wire shapes + narrowing for the overused-words routes (SPEC F221.14-F221.17; STORY-582; PLAN T830):
// `GET/POST /api/talk-words`, `DELETE /api/talk-words/{entry}` and `GET /api/talk-words/usage?entry=`
// (Host `TalkWordsController`). Shape and narrowing only — the component fetches through `apiFetch`.

/** The id of the one rule whose card shows the list (`OverusedWordsRule.Id`). */
export const OVERUSED_WORDS_RULE_ID = "overused-words";

export const TALK_WORDS_URL = "/api/talk-words";

/** The DELETE url for an entry; it is encoded because an entry may hold spaces. */
export function talkWordUrl(entry: string): string {
  return `${TALK_WORDS_URL}/${encodeURIComponent(entry)}`;
}

/** The usage url for a typed word. */
export function talkWordUsageUrl(entry: string): string {
  return `${TALK_WORDS_URL}/usage?entry=${encodeURIComponent(entry)}`;
}

export interface TalkWordEntryDto {
  entry: string;
  shipped: boolean;
}

export interface TalkWordsDto {
  entries: TalkWordEntryDto[];
  /** Shipped entries the owner removed; they can be put back. */
  removed: string[];
}

export type TalkWordAddResult = "added" | "already-there";

export interface TalkWordAddDto {
  entry: string;
  result: TalkWordAddResult;
}

export interface TalkWordExampleDto {
  said: string;
  speaker: string;
}

export interface TalkWordUsageDto {
  entry: string;
  linesWithEntry: number;
  linesChecked: number;
  djs: number;
  examples: TalkWordExampleDto[];
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null;
}

/** Narrows `GET /api/talk-words`; `null` when malformed (the component shows its load error). */
export function narrowTalkWords(raw: unknown): TalkWordsDto | null {
  if (!isRecord(raw) || !Array.isArray(raw["entries"]) || !Array.isArray(raw["removed"])) return null;
  const entries: TalkWordEntryDto[] = [];
  for (const item of raw["entries"]) {
    if (!isRecord(item) || typeof item["entry"] !== "string" || typeof item["shipped"] !== "boolean") return null;
    entries.push({ entry: item["entry"], shipped: item["shipped"] });
  }
  const removed: string[] = [];
  for (const item of raw["removed"]) {
    if (typeof item !== "string") return null;
    removed.push(item);
  }
  return { entries, removed };
}

/** Narrows the `POST /api/talk-words` answer; `null` when malformed. */
export function narrowTalkWordAdd(raw: unknown): TalkWordAddDto | null {
  if (!isRecord(raw) || typeof raw["entry"] !== "string") return null;
  const result = raw["result"];
  if (result !== "added" && result !== "already-there") return null;
  return { entry: raw["entry"], result };
}

/** Narrows `GET /api/talk-words/usage`; `null` when malformed. */
export function narrowTalkWordUsage(raw: unknown): TalkWordUsageDto | null {
  if (!isRecord(raw) || !Array.isArray(raw["examples"])) return null;
  const { entry, linesWithEntry, linesChecked, djs } = raw;
  if (typeof entry !== "string" || typeof linesWithEntry !== "number") return null;
  if (typeof linesChecked !== "number" || typeof djs !== "number") return null;
  const examples: TalkWordExampleDto[] = [];
  for (const item of raw["examples"]) {
    if (!isRecord(item) || typeof item["said"] !== "string" || typeof item["speaker"] !== "string") return null;
    examples.push({ said: item["said"], speaker: item["speaker"] });
  }
  return { entry, linesWithEntry, linesChecked, djs, examples };
}
