// gh-#273: read-only view of the system prompt every break of a DJ shares. Same-origin /api/* rewrite, like the taste inspector.

export interface PersonaPromptResponse {
  systemPrompt: string;
  quirkCount: number;
}

export async function fetchPersonaPrompt(personaId: number): Promise<PersonaPromptResponse> {
  const response = await fetch(`/api/personas/${personaId}/prompt`, {
    credentials: "include",
    cache: "no-store",
  });
  if (!response.ok) {
    throw new Error(`GET /api/personas/${personaId}/prompt failed: ${response.status}`);
  }
  return (await response.json()) as PersonaPromptResponse;
}
