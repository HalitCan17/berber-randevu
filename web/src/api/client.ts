/**
 * Thin fetch wrapper for our ASP.NET API.
 * - Same origin, cookies included (the panel's sign-in cookie).
 * - Unsafe requests carry the anti-forgery token in X-XSRF-TOKEN.
 * - Errors arrive as RFC 7807 problem details; they become an ApiError with the
 *   machine-readable `code` (slot_taken, limit_reached...) and per-field `errors`.
 */

export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
    readonly code?: string,
    readonly errors: Record<string, string[]> = {},
    readonly extra: Record<string, unknown> = {},
  ) {
    super(title);
    this.name = "ApiError";
  }

  /** First message for a form field (API field names are camelCase, like ours). */
  field(name: string): string | undefined {
    return this.errors[name]?.[0];
  }
}

let csrfToken: string | null = null;

/** Forget the token; the next unsafe request fetches a fresh one (needed after sign-in/out). */
export function resetCsrf() {
  csrfToken = null;
}

async function ensureCsrf(): Promise<string> {
  if (!csrfToken) {
    const res = await fetch("/api/auth/csrf", { credentials: "same-origin" });
    if (!res.ok) throw new ApiError(res.status, "Güvenlik doğrulaması alınamadı.");
    csrfToken = ((await res.json()) as { token: string }).token;
  }
  return csrfToken;
}

type Method = "GET" | "POST" | "PUT" | "PATCH" | "DELETE";

export async function api<T>(method: Method, path: string, body?: unknown, opts: { csrf?: boolean } = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: "application/json" };
  if (body !== undefined) headers["Content-Type"] = "application/json";
  if (method !== "GET" && opts.csrf) headers["X-XSRF-TOKEN"] = await ensureCsrf();

  let res: Response;
  try {
    res = await fetch(path, {
      method,
      headers,
      credentials: "same-origin",
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, "Sunucuya ulaşılamadı. İnternet bağlantını kontrol edip tekrar dene.");
  }

  if (res.status === 204) return undefined as T;
  const text = await res.text();
  const data: unknown = text ? JSON.parse(text) : undefined;

  if (!res.ok) {
    const p = (data ?? {}) as { title?: string; code?: string; errors?: Record<string, string[]> } & Record<string, unknown>;
    const { title, code, errors, ...extra } = p;
    throw new ApiError(res.status, title ?? fallbackTitle(res.status), code, errors ?? {}, extra);
  }
  return data as T;
}

function fallbackTitle(status: number): string {
  if (status === 429) return "Çok sık denedin. Bir dakika bekleyip tekrar dene.";
  if (status >= 500) return "Sunucuda bir sorun oluştu. Biraz sonra tekrar dene.";
  return "İstek tamamlanamadı.";
}
