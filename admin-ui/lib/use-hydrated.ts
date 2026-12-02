import { useSyncExternalStore } from "react";

const subscribe = (): (() => void) => () => {};

/**
 * False during the server render and the browser's hydration pass, true from the next render on. Gate anything
 * that formats in the browser's own time zone behind it: the server renders in UTC, so formatting there and again
 * in the browser gives different text and React throws a hydration error (#418).
 */
export function useHydrated(): boolean {
  return useSyncExternalStore(
    subscribe,
    () => true,
    () => false
  );
}
