export const esc = (s) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
export const $ = (sel, root = document) => root.querySelector(sel);
export const $$ = (sel, root = document) => [...root.querySelectorAll(sel)];

export const money = (n) => Number(n || 0).toLocaleString("ru-RU") + " ₸";

export function ago(d) {
  const s = (Date.now() - new Date(d).getTime()) / 1000;
  if (s < 60) return "только что";
  if (s < 3600) return Math.floor(s / 60) + " мин назад";
  if (s < 86400) return Math.floor(s / 3600) + " ч назад";
  if (s < 86400 * 7) return Math.floor(s / 86400) + " дн назад";
  return new Date(d).toLocaleDateString("ru-RU");
}

export const fmt = (d) => new Date(d).toLocaleString("ru-RU", { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" });

export const CATS = {
  shop: "🛒 Покупки", transport: "🚗 Подвезти", home: "🔧 По дому", pets: "🐾 Питомцы",
  tech: "💻 Техника", elderly: "👵 Пожилым", study: "📚 Учёба", other: "✨ Другое"
};

export const STATUS = {
  awaiting_payment: ["Ждёт оплаты", "gold"], open: ["Ждёт помощи", ""], taken: ["В работе", "blue"],
  claimed: ["Ждёт подтверждения", "violet"], disputed: ["Спор", "red"], done: ["Выполнено", "gray"], cancelled: ["Отменено", "gray"]
};

let toastTimer;
export function toast(msg) {
  document.querySelector(".toast")?.remove();
  clearTimeout(toastTimer);
  const t = document.createElement("div");
  t.className = "toast";
  t.textContent = msg;
  document.body.appendChild(t);
  toastTimer = setTimeout(() => t.remove(), 3200);
}

/** Нижний лист. Возвращает { el, close }. */
export function sheet(html, onClose) {
  const ov = document.createElement("div");
  ov.className = "overlay";
  ov.innerHTML = `<div class="sheet">${html}</div>`;
  const close = () => { ov.remove(); onClose?.(); };
  ov.addEventListener("click", (e) => { if (e.target === ov || e.target.closest("[data-close]")) close(); });
  document.body.appendChild(ov);
  return { el: ov.querySelector(".sheet"), close };
}

export function confirmBox(text, okText = "Да", danger = false) {
  return new Promise((resolve) => {
    let done = false;
    const s = sheet(`<h3>${esc(text)}</h3><div class="actions">
      <button class="btn light" data-close>Отмена</button>
      <button class="btn ${danger ? "danger" : ""}" data-ok>${esc(okText)}</button></div>`, () => { if (!done) resolve(false); });
    s.el.querySelector("[data-ok]").onclick = () => { done = true; s.close(); resolve(true); };
  });
}

/** Простая форма в листе: fields = [{name,label,type,placeholder,value}] */
export function formBox(title, fields, okText = "Готово") {
  return new Promise((resolve) => {
    let done = false;
    const inputs = fields.map((f) => `<label class="f">${esc(f.label)}</label>` +
      (f.type === "textarea"
        ? `<textarea name="${f.name}" placeholder="${esc(f.placeholder || "")}">${esc(f.value || "")}</textarea>`
        : `<input name="${f.name}" type="${f.type || "text"}" placeholder="${esc(f.placeholder || "")}" value="${esc(f.value || "")}">`)).join("");
    const s = sheet(`<h3>${esc(title)}</h3><form>${inputs}<div class="actions">
      <button type="button" class="btn light" data-close>Отмена</button><button class="btn">${esc(okText)}</button></div></form>`,
      () => { if (!done) resolve(null); });
    s.el.querySelector("form").onsubmit = (e) => {
      e.preventDefault();
      done = true;
      resolve(Object.fromEntries(new FormData(e.target)));
      s.close();
    };
    s.el.querySelector("input,textarea")?.focus();
  });
}

export const spinner = () => `<div class="spinner"></div>`;
export const empty = (icon, text) => `<div class="empty"><span class="i">${icon}</span>${esc(text)}</div>`;
export const initial = (name) => esc((name || "?").slice(0, 1).toUpperCase());

/** Обработчик кнопки с блокировкой на время запроса и показом ошибки. */
export async function busy(btn, fn) {
  if (btn) btn.disabled = true;
  try { return await fn(); }
  catch (e) { toast(e.message || "Ошибка"); }
  finally { if (btn) btn.disabled = false; }
}
