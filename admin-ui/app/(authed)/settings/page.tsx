import type { ReactNode } from "react";
import { cookies } from "next/headers";
import { apiGet } from "@/lib/api";
import type { LibraryDto } from "@/lib/library";
import { PronunciationRulesControl } from "./PronunciationRulesControl";
import { SettingsForm } from "./SettingsForm";
import { StationImageControl } from "./StationImageControl";
import type { SettingDto } from "./SettingsForm";

// Settings are mutable (operators write via the API); always re-render from the server.
export const dynamic = "force-dynamic";
export const fetchCache = "force-no-store";

// Next calls every page with a props object; this route has no dynamic segments to read (settings
// are a single global resource), but settings-server.spec.ts calls SettingsPage({}) to mirror
// Next's real invocation shape — the empty destructure keeps that call site type-checking without
// binding an unused name.
export default async function SettingsPage({}: Record<string, never>): Promise<ReactNode> {
  const cookieStore = await cookies();
  const cookieStr = cookieStore.toString();

  const [settingsResp, librariesResp, stationImageToken] = await Promise.all([
    apiGet("/api/settings", { cookies: cookieStr }),
    apiGet("/api/libraries", { cookies: cookieStr }),
    fetchStationImageToken(cookieStr),
  ]);

  if (settingsResp.status === 403) {
    return (
      <main>
        <h1 className="font-display text-[1.35rem] font-semibold text-ink">Settings</h1>
        <p className="mt-2 text-[0.85rem] text-mute">You do not have permission to view settings.</p>
      </main>
    );
  }

  if (!settingsResp.ok) {
    return (
      <main>
        <h1 className="font-display text-[1.35rem] font-semibold text-ink">Settings</h1>
        <p className="mt-2 text-[0.85rem] text-mute">Unable to load settings.</p>
      </main>
    );
  }

  const settings = (await settingsResp.json()) as SettingDto[];

  // Libraries are used to populate the SafeScope picker; fall back to empty list
  // if the libraries endpoint is unavailable so the rest of the settings page still renders.
  let libraries: LibraryDto[] = [];
  if (librariesResp.ok) {
    libraries = (await librariesResp.json()) as LibraryDto[];
  }

  return (
    <main>
      <h1 className="font-display text-[1.35rem] font-semibold text-ink">Settings</h1>
      <div className="mt-4">
        {/* T145 (SPEC F97, F100.3, STORY-254, review F3) — PronunciationRulesControl is a
            dedicated-API surface (reads a merged station∪persona view no settings key carries;
            writes immediately, never the page-wide Save batch), so it can't register in
            SettingsForm's per-key SETTING_CONTROL_REGISTRY. Threaded in via `trailingContent`
            rather than SettingsForm importing it directly: it lands at the end of the page, after
            every section card (T576 — the former TTS tabpanel is gone, every section renders on
            one page now), while every other SettingsForm consumer — including its own jsdom spec
            suite — stays unaware this component exists. */}
        <SettingsForm
          settings={settings}
          libraries={libraries}
          // The element crosses from this server page into SettingsForm; React's dev check wants it keyed.
          trailingContent={[
            // gh-#552 — the station image writes through its own route, like pronunciation rules.
            <StationImageControl key="station-image" initialToken={stationImageToken} />,
            <PronunciationRulesControl key="pronunciation-rules" />,
          ]}
        />
      </div>
    </main>
  );
}

/**
 * gh-#552 — the station image's token off `GET /api/stations` (the layout's own bytes-free read), so the
 * Settings page knows whether a custom image exists without probing the image route. Null on any failure:
 * the control then shows the GenWave logo line.
 */
async function fetchStationImageToken(cookieHeader: string): Promise<string | null> {
  try {
    const response = await apiGet("/api/stations", { cookies: cookieHeader });
    if (!response.ok) return null;
    const stations = (await response.json()) as { stationImageToken?: string | null }[];
    const token = Array.isArray(stations) ? stations[0]?.stationImageToken : null;
    return typeof token === "string" && token !== "" ? token : null;
  } catch {
    return null;
  }
}
