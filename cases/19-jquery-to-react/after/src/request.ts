// Everything the old application did for a request without the screen's code saying so. Part of it came from
// jQuery itself ($.ajax), the rest from site.js, a file loaded on every page that no screen ever mentioned.
import { useSyncExternalStore } from 'react';

export class RequestError extends Error {
  constructor(public readonly status: number, public readonly body: any) {
    super(`HTTP ${status}`);
  }
}

// ---- two facts about requests that any component may show ----
function store<T>(initial: T) {
  let value = initial;
  const listeners = new Set<() => void>();
  return {
    set(next: T) { value = next; listeners.forEach((listener) => listener()); },
    get: () => value,
    subscribe(listener: () => void) { listeners.add(listener); return () => { listeners.delete(listener); }; },
  };
}
const running = store(0);          // site.js: ajaxStart / ajaxStop
const sessionExpired = store(false);   // site.js: ajaxError with status 401

export const useBusy = () => useSyncExternalStore(running.subscribe, () => running.get() > 0);
export const useSessionExpired = () => useSyncExternalStore(sessionExpired.subscribe, sessionExpired.get);

// ---- the body, written the way jQuery.param writes it ----
// { customer: 'Anna', lines: [{ sku: 'A-100' }] } becomes customer=Anna&lines[0][sku]=A-100, which is what
// the backend has been reading for years. JSON would arrive as a body with no fields in it.
function addField(fields: URLSearchParams, name: string, value: unknown) {
  if (Array.isArray(value)) {
    value.forEach((item, index) => addField(fields, `${name}[${typeof item === 'object' && item !== null ? index : ''}]`, item));
  } else if (typeof value === 'object' && value !== null) {
    for (const [key, item] of Object.entries(value)) addField(fields, `${name}[${key}]`, item);
  } else {
    fields.append(name, value === null || value === undefined ? '' : String(value));
  }
}

export function formEncoded(data: Record<string, unknown>): URLSearchParams {
  const fields = new URLSearchParams();
  for (const [name, value] of Object.entries(data)) addField(fields, name, value);
  return fields;
}

export async function request(method: string, url: string, data?: Record<string, unknown>, signal?: AbortSignal): Promise<any> {
  const headers: Record<string, string> = {
    // jQuery adds this to every same-origin request. The backend uses it to answer a script with 401
    // where it would send a browser to the sign-in page.
    'X-Requested-With': 'XMLHttpRequest',
    // site.js: $.ajaxSetup({ headers: ... })
    'X-CSRF-Token': document.querySelector<HTMLMetaElement>('meta[name="csrf-token"]')?.content ?? '',
  };

  running.set(running.get() + 1);
  try {
    // A URLSearchParams body sets Content-Type: application/x-www-form-urlencoded;charset=UTF-8.
    const response = await fetch(url, { method, headers, body: data && formEncoded(data), signal });

    // fetch resolves for every status. $.ajax called .fail() for anything outside 2xx.
    if (!response.ok) {
      if (response.status === 401) sessionExpired.set(true);
      throw new RequestError(response.status, await response.json().catch(() => null));
    }
    // 204 has no body, and response.json() throws on an empty one.
    return response.status === 204 ? null : await response.json();
  } finally {
    running.set(running.get() - 1);
  }
}
