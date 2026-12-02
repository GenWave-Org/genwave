/**
 * The admin UI's browser security headers (gh-#346), served from `next.config.ts`'s `headers()` on every path.
 *
 * Looser than the spectator page's policy (`SpectatorSecurityHeadersMiddleware`): Next.js inlines its own bootstrap
 * scripts and React sets inline styles, so `script-src`/`style-src` keep `'unsafe-inline'` (no nonce wiring). Everything
 * else is same-origin — the API, theme.css and fonts arrive through Next's rewrites — plus `blob:` for the audio
 * previews and font specimens the catalog builds in the browser. Development adds `'unsafe-eval'` (React's dev
 * tooling) and `ws:` (hot reload); production never does.
 */
export function contentSecurityPolicy(dev: boolean): string {
  const directives: [string, string][] = [
    ["default-src", "'self'"],
    ["script-src", dev ? "'self' 'unsafe-inline' 'unsafe-eval'" : "'self' 'unsafe-inline'"],
    ["style-src", "'self' 'unsafe-inline'"],
    ["img-src", "'self' data: blob:"],
    ["font-src", "'self' data: blob:"],
    ["media-src", "'self' blob:"],
    ["connect-src", dev ? "'self' ws:" : "'self'"],
    ["object-src", "'none'"],
    ["base-uri", "'self'"],
    ["form-action", "'self'"],
    ["frame-ancestors", "'none'"],
  ];
  return directives.map(([name, value]) => `${name} ${value}`).join("; ");
}

export function securityHeaders(dev: boolean): { key: string; value: string }[] {
  return [
    { key: "Content-Security-Policy", value: contentSecurityPolicy(dev) },
    { key: "X-Frame-Options", value: "DENY" },
    { key: "X-Content-Type-Options", value: "nosniff" },
    { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
    { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=()" },
  ];
}
