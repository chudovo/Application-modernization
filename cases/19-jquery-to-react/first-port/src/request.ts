// The first port: one helper for all requests, as most React code bases have it.
export async function request(method: string, url: string, data?: unknown): Promise<any> {
  const response = await fetch(url, {
    method,
    headers: data ? { 'Content-Type': 'application/json' } : undefined,
    body: data ? JSON.stringify(data) : undefined,
  });
  return response.json();
}
