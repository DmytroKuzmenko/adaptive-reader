/**
 * The page to open after signing in. Only same-app paths are accepted, so a crafted `?returnUrl=` cannot send the
 * user to another site, and never back to the login page itself.
 */
export function safeReturnUrl(raw: string | null | undefined, fallback = '/library'): string {
  if (!raw || !raw.startsWith('/') || raw.startsWith('//') || raw.includes('\\')) return fallback;
  if (raw === '/login' || raw.startsWith('/login?') || raw.startsWith('/login/')) return fallback;
  return raw;
}
