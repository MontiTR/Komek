let token = "";
try { token = localStorage.getItem("jwt") || ""; } catch { /* приватный режим */ }

export class ApiError extends Error {
  constructor(message, status) { super(message); this.status = status; }
}

export const session = {
  get token() { return token; },
  get loggedIn() { return !!token; },
  set(t) {
    token = t || "";
    try { t ? localStorage.setItem("jwt", t) : localStorage.removeItem("jwt"); } catch { /* ignore */ }
  }
};

export async function api(method, url, body) {
  const headers = { "Content-Type": "application/json" };
  if (token) headers.Authorization = "Bearer " + token;

  let res;
  try {
    res = await fetch(url, { method, headers, body: body === undefined ? undefined : JSON.stringify(body) });
  } catch {
    throw new ApiError("Нет соединения с интернетом", 0);
  }

  const raw = await res.text();
  let data = null;
  try { data = raw ? JSON.parse(raw) : null; } catch { data = raw; }

  if (res.status === 401 && token) {
    session.set("");
    window.dispatchEvent(new Event("auth-lost"));
  }
  if (!res.ok) throw new ApiError(typeof data === "string" && data ? data : "Ошибка " + res.status, res.status);
  return data;
}

export const get = (u) => api("GET", u);
export const post = (u, b) => api("POST", u, b ?? {});
export const put = (u, b) => api("PUT", u, b ?? {});
export const del = (u, b) => api("DELETE", u, b);
