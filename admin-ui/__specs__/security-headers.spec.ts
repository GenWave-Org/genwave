// gh-#346 — the admin UI's browser security headers.
import { describe, expect, it } from "@jest/globals";
import { contentSecurityPolicy, securityHeaders } from "@/lib/security-headers";

function directive(policy: string, name: string): string | undefined {
  return policy
    .split(";")
    .map((part) => part.trim())
    .find((part) => part.startsWith(`${name} `));
}

describe("Feature: the admin UI sends security headers (gh-#346)", () => {
  describe("Scenario: the production policy", () => {
    const policy = contentSecurityPolicy(false);

    it("denies framing", () => {
      expect(directive(policy, "frame-ancestors")).toBe("frame-ancestors 'none'");
      expect(securityHeaders(false)).toContainEqual({ key: "X-Frame-Options", value: "DENY" });
    });

    it("keeps everything same-origin by default", () => {
      expect(directive(policy, "default-src")).toBe("default-src 'self'");
      expect(directive(policy, "connect-src")).toBe("connect-src 'self'");
    });

    it("never allows eval or plugins", () => {
      expect(policy).not.toContain("'unsafe-eval'");
      expect(directive(policy, "object-src")).toBe("object-src 'none'");
    });

    it("allows the blob: audio previews and font specimens", () => {
      expect(directive(policy, "media-src")).toContain("blob:");
      expect(directive(policy, "font-src")).toContain("blob:");
    });

    it("sends nosniff and a referrer policy", () => {
      expect(securityHeaders(false)).toEqual(
        expect.arrayContaining([
          { key: "X-Content-Type-Options", value: "nosniff" },
          { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
        ])
      );
    });
  });

  describe("Scenario: development", () => {
    it("adds eval and hot-reload sockets only there", () => {
      const policy = contentSecurityPolicy(true);
      expect(directive(policy, "script-src")).toContain("'unsafe-eval'");
      expect(directive(policy, "connect-src")).toBe("connect-src 'self' ws:");
    });
  });
});
