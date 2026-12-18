"use client";

import { useId, useLayoutEffect, useRef, type KeyboardEvent, type ReactNode } from "react";
import { Button } from "@/components/ui/button";
import { LOAD_ERROR, useTalkWordList, usageSummary, type FocusRequest } from "./use-talk-word-list";

// A busy button stays focusable and clickable (`disabled` or `pointer-events-none` would drop focus in
// Chrome); it is only dimmed, and the handlers ignore the click.
const DIMMED = "aria-disabled:opacity-50";

/** True when focus is on the page body or on the very button that was just used, so moving it is safe. */
function focusIsFree(target: FocusRequest): boolean {
  const active = document.activeElement;
  if (active === null || active === document.body) return true;
  return active instanceof HTMLElement && active.dataset.focusEntry === target.entry && active.dataset.focusGroup === target.group;
}

/** The overused-words list inside its rule's card (SPEC F221.17). */
export function TalkWordList(): ReactNode {
  const inputId = useId();
  const rootRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);
  const { list, typed, check, adding, working, status, inputError, alreadyListed, failures, change, runCheck, add, remove, putBack, takeFocusRequest } =
    useTalkWordList();

  // After a Remove or Put back button goes away, keep focus on the list rather than the page body.
  useLayoutEffect(() => {
    const target = takeFocusRequest();
    const root = rootRef.current;
    if (target === null || root === null || !focusIsFree(target)) return;
    const group = (name: string): HTMLElement[] => Array.from(root.querySelectorAll<HTMLElement>(`[data-focus-group="${name}"]`));
    const same = group(target.group);
    // A save that failed may leave the pressed row in place: then focus is already on its button.
    if (same.some((button) => button.dataset.focusEntry === target.entry)) return;
    const other = group(target.group === "remove" ? "put-back" : "remove");
    const next = same[Math.min(target.index, same.length - 1)] ?? other[0] ?? inputRef.current;
    next?.focus();
  }, [list, takeFocusRequest]);

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>): void {
    if (event.key !== "Enter" || event.nativeEvent.isComposing) return;
    event.preventDefault();
    void runCheck();
  }

  const hasWord = typed.trim() !== "";
  const checking = check.kind === "busy";

  return (
    <div ref={rootRef} className="mt-4 border-t border-line pt-3 text-[0.85rem]">
      <h3 className="text-[0.9rem] font-semibold text-ink">Words and phrases on the list</h3>
      <p className="mt-1 text-mute">
        Each form of a word is its own entry. For example, “journey” does not catch “journeys”, so add both.
      </p>

      <div className="mt-3 flex flex-wrap items-end gap-2">
        <div className="flex flex-col gap-1">
          <label htmlFor={inputId} className="text-[0.8rem] text-mute">
            Word or phrase
          </label>
          <input
            id={inputId}
            ref={inputRef}
            type="text"
            value={typed}
            onChange={(event) => change(event.target.value)}
            onKeyDown={onKeyDown}
            className="h-10 rounded-[6px] border border-line bg-surface px-3 text-[0.85rem] text-ink outline-none focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-accent"
          />
        </div>
        <Button
          variant="secondary"
          className={DIMMED}
          onClick={() => void runCheck()}
          aria-disabled={!hasWord || checking}
          aria-busy={checking}
        >
          {checking ? "Checking…" : "Check"}
        </Button>
        <Button className={DIMMED} onClick={() => void add()} aria-disabled={!hasWord || adding} aria-busy={adding}>
          {adding ? "Adding…" : "Add"}
        </Button>
      </div>

      {check.kind === "done" && (
        <div className="mt-2">
          <p className="text-ink">{usageSummary(check.usage)}</p>
          {alreadyListed && <p className="mt-1 text-mute">Already on the list.</p>}
          {check.usage.examples.length > 0 && (
            <ul className="mt-2 flex flex-col gap-2">
              {check.usage.examples.map((example, index) => (
                <li key={index} className="rounded-[6px] border border-line p-3">
                  <p className="break-words text-ink">{example.said}</p>
                  <p className="mt-1 text-[0.8rem] text-mute">{example.speaker}</p>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}

      <p role="status" className="mt-2 text-ink">
        {status}
      </p>
      {inputError !== null && (
        <p role="alert" className="mt-2 text-danger">
          {inputError}
        </p>
      )}
      {failures.map((failure) => (
        <p key={`${failure.kind}:${failure.entry}`} role="alert" className="mt-2 text-danger">
          {failure.text}
        </p>
      ))}

      {list.kind === "loading" && <p className="mt-3 text-mute">Loading…</p>}
      {list.kind === "failed" && (
        <p role="alert" className="mt-3 text-danger">
          {LOAD_ERROR}
        </p>
      )}
      {list.kind === "loaded" && (
        <>
          {list.words.entries.length === 0 ? (
            <p className="mt-3 text-mute">The list is empty.</p>
          ) : (
            <ul className="mt-3 flex flex-wrap gap-2" aria-label="Entries on the list">
              {list.words.entries.map((item, index) => (
                <li key={item.entry} className="flex items-center gap-1 rounded-[6px] border border-line pl-3 text-ink">
                  <span className="break-words">{item.entry}</span>
                  <Button
                    variant="secondary"
                    className={`border-0 ${DIMMED}`}
                    data-focus-group="remove"
                    data-focus-entry={item.entry}
                    aria-label={`Remove ${item.entry}`}
                    aria-disabled={working.has(item.entry)}
                    onClick={() => void remove(item.entry, item.shipped, index)}
                  >
                    Remove
                  </Button>
                </li>
              ))}
            </ul>
          )}

          {list.words.removed.length > 0 && (
            <div className="mt-3">
              <h4 className="text-[0.85rem] font-semibold text-ink">Removed</h4>
              <ul className="mt-2 flex flex-wrap gap-2" aria-label="Removed entries">
                {list.words.removed.map((entry, index) => (
                  <li key={entry} className="flex items-center gap-1 rounded-[6px] border border-line pl-3 text-mute">
                    <span className="break-words">{entry}</span>
                    <Button
                      variant="secondary"
                      className={`border-0 ${DIMMED}`}
                      data-focus-group="put-back"
                      data-focus-entry={entry}
                      aria-label={`Put back ${entry}`}
                      aria-disabled={working.has(entry)}
                      onClick={() => void putBack(entry, index)}
                    >
                      Put back
                    </Button>
                  </li>
                ))}
              </ul>
            </div>
          )}
        </>
      )}
    </div>
  );
}
