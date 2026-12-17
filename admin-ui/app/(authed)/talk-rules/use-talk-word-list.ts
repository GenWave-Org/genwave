"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { apiFetch, isApiFetchResponseError } from "@/lib/api-fetch";
import { readProblemDetails } from "@/lib/problem-details";
import {
  narrowTalkWordAdd,
  narrowTalkWords,
  narrowTalkWordUsage,
  talkWordUrl,
  talkWordUsageUrl,
  TALK_WORDS_URL,
  type TalkWordAddDto,
  type TalkWordsDto,
  type TalkWordUsageDto,
} from "@/lib/talk-words-api";

export type ListState = { kind: "loading" } | { kind: "failed" } | { kind: "loaded"; words: TalkWordsDto };
export type CheckState = { kind: "idle" } | { kind: "busy" } | { kind: "done"; usage: TalkWordUsageDto };
export type FocusGroup = "remove" | "put-back";
/** Where focus should land once the button that held it has gone away. */
export interface FocusRequest {
  group: FocusGroup;
  index: number;
  entry: string;
}
export type FailureKind = "not-removed" | "not-put-back" | "not-read";
/** A failed Remove, Put back or list read. A read has no entry of its own: its `entry` is "". */
export interface Failure {
  kind: FailureKind;
  entry: string;
  text: string;
}

/** The Add or Check error; `addedWord` is set when it says an add was not saved. */
interface InputProblem {
  text: string;
  addedWord: string | null;
}

interface ReloadRequest {
  /** Whether a failed read says so, instead of failing quietly. */
  announceFailure: boolean;
  focus: FocusRequest | null;
}

export const LOAD_ERROR = "Could not load the list.";
export const NOT_SAVED = "The change was not saved.";
export const CHECK_ERROR = "Could not check that word.";
const JSON_HEADERS = { "Content-Type": "application/json" };
const NOT_FOUND = 404;
const BAD_REQUEST = 400;
const QUIET_RELOAD: ReloadRequest = { announceFailure: false, focus: null };

function count(value: number): string {
  return value.toLocaleString("en-US");
}

function plural(value: number, one: string, many: string): string {
  return `${count(value)} ${value === 1 ? one : many}`;
}

/** "Aired in 47 of 4,476 lines last week, by 9 DJs." — or the plain no-use line. */
export function usageSummary(usage: TalkWordUsageDto): string {
  if (usage.linesWithEntry === 0) return "Did not air last week.";
  return `Aired in ${count(usage.linesWithEntry)} of ${plural(usage.linesChecked, "line", "lines")} last week, by ${plural(usage.djs, "DJ", "DJs")}.`;
}

/** The server's own reason for a 400; any other failure gets the fallback. */
async function failureText(err: unknown, fallback: string): Promise<string> {
  if (isApiFetchResponseError(err) && err.status === BAD_REQUEST) return (await readProblemDetails(err)).detail;
  return fallback;
}

/** Names the entry, so a failure stays clear beside other changes. */
async function notSavedText(err: unknown, entry: string, verb: "added" | "removed" | "put back"): Promise<string> {
  return `“${entry}” was not ${verb}. ${await failureText(err, NOT_SAVED)}`;
}

/** The owner's own entries come after the shipped ones, in code-unit order (the server's `Ordinal`). */
function insertOwn(words: TalkWordsDto, entry: string): TalkWordsDto {
  const at = words.entries.findIndex((item) => !item.shipped && item.entry > entry);
  const entries = [...words.entries];
  entries.splice(at === -1 ? entries.length : at, 0, { entry, shipped: false });
  return { entries, removed: words.removed };
}

/** Shows an entry the server accepted: a removed shipped one comes back as shipped, a new one as the owner's own. */
function withAdded(words: TalkWordsDto, entry: string): TalkWordsDto {
  if (words.entries.some((item) => item.entry === entry)) return words;
  if (!words.removed.includes(entry)) return insertOwn(words, entry);
  return {
    entries: [...words.entries, { entry, shipped: true }],
    removed: words.removed.filter((item) => item !== entry),
  };
}

function withoutEntry(words: TalkWordsDto, entry: string, shipped: boolean): TalkWordsDto {
  return {
    entries: words.entries.filter((item) => item.entry !== entry),
    removed: shipped && !words.removed.includes(entry) ? [...words.removed, entry] : words.removed,
  };
}

/** One failure per kind and entry: a new one replaces the old one. */
function withFailure(failures: readonly Failure[], failure: Failure): readonly Failure[] {
  return [...failures.filter((item) => item.kind !== failure.kind || item.entry !== failure.entry), failure];
}

/** True when a list the server sent shows this failure is no longer true. */
function disprovedBy(failure: Failure, words: TalkWordsDto): boolean {
  const listed = words.entries.some((item) => item.entry === failure.entry);
  if (failure.kind === "not-read") return true;
  return failure.kind === "not-removed" ? !listed : listed;
}

export interface TalkWordListModel {
  list: ListState;
  typed: string;
  check: CheckState;
  adding: boolean;
  working: ReadonlySet<string>;
  status: string;
  inputError: string | null;
  failures: readonly Failure[];
  change: (text: string) => void;
  runCheck: () => Promise<void>;
  add: () => Promise<void>;
  remove: (entry: string, shipped: boolean, index: number) => Promise<void>;
  putBack: (entry: string, index: number) => Promise<void>;
  takeFocusRequest: () => FocusRequest | null;
}

/** State and saving for the overused-words list (SPEC F221.17). Changes are saved first and shown after,
 * so a failed save leaves the list as it was and two quick changes never undo each other. A list read
 * never replaces a change that landed while it was out.
 * Messages: an error stays until it is no longer true, and the list the server sends is the truth. When a
 * read lands it drops every read failure, every "not removed" for an entry no longer listed, every "not put
 * back" for an entry now listed, and an add error whose word is now listed; the rest stay. A success for the
 * same entry also drops that entry's failures, and a 404 drops its "not removed". Typing clears the status
 * line and the Add and Check error, and pressing Add or Check clears that error too. */
export function useTalkWordList(): TalkWordListModel {
  const [list, setList] = useState<ListState>({ kind: "loading" });
  const [reloadTick, setReloadTick] = useState(0);
  const [typed, setTyped] = useState("");
  const [check, setCheck] = useState<CheckState>({ kind: "idle" });
  const [adding, setAdding] = useState(false);
  const [working, setWorking] = useState<ReadonlySet<string>>(new Set());
  const [status, setStatus] = useState("");
  const [inputProblem, setInputProblem] = useState<InputProblem | null>(null);
  const [failures, setFailures] = useState<readonly Failure[]>([]);
  const typedRef = useRef("");
  const checkToken = useRef(0);
  const changes = useRef(0);
  const loadedOnce = useRef(false);
  const reloadRequest = useRef<ReloadRequest>(QUIET_RELOAD);
  const focusRequest = useRef<FocusRequest | null>(null);

  useEffect(() => {
    let cancelled = false;
    const request = reloadRequest.current;
    reloadRequest.current = QUIET_RELOAD;

    async function load(): Promise<void> {
      try {
        for (;;) {
          const seen = changes.current;
          const response = await apiFetch(TALK_WORDS_URL);
          const words = narrowTalkWords((await response.json()) as unknown);
          if (words === null) throw new Error("Unexpected list");
          if (cancelled) return;
          // A change landed while this read was out: it may be older than that change, so read again.
          if (seen !== changes.current) continue;
          loadedOnce.current = true;
          focusRequest.current = request.focus;
          setList({ kind: "loaded", words });
          setFailures((prev) => prev.filter((failure) => !disprovedBy(failure, words)));
          setInputProblem((prev) => (prev?.addedWord != null && words.entries.some((item) => item.entry === prev.addedWord) ? null : prev));
          return;
        }
      } catch {
        if (cancelled) return;
        if (!loadedOnce.current) setList({ kind: "failed" });
        else if (request.announceFailure) setFailures((prev) => withFailure(prev, { kind: "not-read", entry: "", text: LOAD_ERROR }));
      }
    }

    void load();
    return () => {
      cancelled = true;
    };
  }, [reloadTick]);

  function reload(request: ReloadRequest): void {
    reloadRequest.current = request;
    setList((prev) => (prev.kind === "failed" ? { kind: "loading" } : prev));
    setReloadTick((tick) => tick + 1);
  }

  const takeFocusRequest = useCallback((): FocusRequest | null => {
    const request = focusRequest.current;
    focusRequest.current = null;
    return request;
  }, []);

  function setTypedText(text: string): void {
    typedRef.current = text;
    setTyped(text);
  }

  function cancelCheck(): void {
    checkToken.current += 1;
    setCheck({ kind: "idle" });
  }

  function change(text: string): void {
    setTypedText(text);
    cancelCheck();
    setStatus("");
    setInputProblem(null);
  }

  /** Runs `show` only while `word` is still the typed word, so a late answer never sits beside a newer word. */
  function say(word: string, show: () => void): void {
    if (typedRef.current.trim() === word) show();
  }

  function markWorking(entry: string, on: boolean): void {
    setWorking((prev) => {
      const next = new Set(prev);
      if (on) next.add(entry);
      else next.delete(entry);
      return next;
    });
  }

  async function runCheck(): Promise<void> {
    const word = typed.trim();
    if (word === "" || check.kind === "busy") return;
    const token = ++checkToken.current;
    setStatus("");
    setInputProblem(null);
    setCheck({ kind: "busy" });
    try {
      const response = await apiFetch(talkWordUsageUrl(word));
      const usage = narrowTalkWordUsage((await response.json()) as unknown);
      if (usage === null) throw new Error("Unexpected usage");
      if (token === checkToken.current) setCheck({ kind: "done", usage });
    } catch (err) {
      const text = await failureText(err, CHECK_ERROR);
      if (token !== checkToken.current) return;
      setCheck({ kind: "idle" });
      setInputProblem({ text, addedWord: null });
    }
  }

  /** The POST shared by Add and Put back; returns the entry the server tidied. */
  async function postEntry(entry: string): Promise<TalkWordAddDto> {
    const response = await apiFetch(TALK_WORDS_URL, {
      method: "POST",
      headers: JSON_HEADERS,
      body: JSON.stringify({ entry }),
    });
    const added = narrowTalkWordAdd((await response.json()) as unknown);
    if (added === null) throw new Error("Unexpected answer");
    return added;
  }

  /** Shows a saved change at once and clears that entry's old failure. With `reread`, or a list not loaded yet,
   * the list is read again so it comes back in the server's order. */
  function showChange(entry: string, update: (words: TalkWordsDto) => TalkWordsDto, focus: FocusRequest | null, reread: boolean): void {
    changes.current += 1;
    focusRequest.current = focus;
    setFailures((prev) => prev.filter((item) => item.entry !== entry));
    setList((prev) => (prev.kind === "loaded" ? { kind: "loaded", words: update(prev.words) } : prev));
    if (reread || !loadedOnce.current) reload(QUIET_RELOAD);
  }

  async function add(): Promise<void> {
    const sent = typed;
    const word = sent.trim();
    if (word === "" || adding) return;
    cancelCheck();
    setStatus("");
    setInputProblem(null);
    setAdding(true);
    try {
      const added = await postEntry(word);
      if (added.result === "already-there") {
        // The list on screen may be missing this entry (a lost answer, a list that never loaded).
        reload(QUIET_RELOAD);
        say(word, () => setStatus(`“${added.entry}” is already on the list.`));
        return;
      }
      const cameBack = list.kind === "loaded" && list.words.removed.includes(added.entry);
      showChange(added.entry, (words) => withAdded(words, added.entry), null, cameBack);
      setStatus(`Added ${added.entry}.`);
      if (typedRef.current === sent) {
        setTypedText("");
        cancelCheck();
      }
    } catch (err) {
      const text = await notSavedText(err, word, "added");
      const refused = isApiFetchResponseError(err) && err.status === BAD_REQUEST;
      say(word, () => setInputProblem({ text, addedWord: refused ? null : word }));
    } finally {
      setAdding(false);
    }
  }

  async function remove(entry: string, shipped: boolean, index: number): Promise<void> {
    if (working.has(entry)) return;
    setStatus("");
    markWorking(entry, true);
    const focus: FocusRequest = { group: "remove", index, entry };
    try {
      await apiFetch(talkWordUrl(entry), { method: "DELETE" });
      showChange(entry, (words) => withoutEntry(words, entry, shipped), focus, shipped);
      setStatus(`Removed ${entry}.`);
    } catch (err) {
      if (isApiFetchResponseError(err) && err.status === NOT_FOUND) {
        // Already gone: the server just said so, so an earlier "not removed" is untrue. Show the list as it has it.
        setFailures((prev) => prev.filter((item) => item.kind !== "not-removed" || item.entry !== entry));
        reload({ announceFailure: true, focus });
      } else {
        const text = await notSavedText(err, entry, "removed");
        setFailures((prev) => withFailure(prev, { kind: "not-removed", entry, text }));
      }
    } finally {
      markWorking(entry, false);
    }
  }

  async function putBack(entry: string, index: number): Promise<void> {
    if (working.has(entry)) return;
    setStatus("");
    markWorking(entry, true);
    try {
      const added = await postEntry(entry);
      showChange(added.entry, (words) => withAdded(words, added.entry), { group: "put-back", index, entry }, true);
      setStatus(`Put back ${added.entry}.`);
    } catch (err) {
      const text = await notSavedText(err, entry, "put back");
      setFailures((prev) => withFailure(prev, { kind: "not-put-back", entry, text }));
    } finally {
      markWorking(entry, false);
    }
  }

  return { list, typed, check, adding, working, status, inputError: inputProblem?.text ?? null, failures, change, runCheck, add, remove, putBack, takeFocusRequest };
}
