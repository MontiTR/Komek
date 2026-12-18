import { get, post, session } from "./api.js";
import { $, $$, esc, toast, spinner, busy } from "./ui.js";
import * as req from "./requests.js";
import * as social from "./social.js";
import * as prof from "./profile.js";

export const state = { me: null, config: null, unread: 0 };

const routes = {
  feed: req.feed,
  request: req.detail,
  new: req.create,
  my: req.mine,
  chats: social.chats,
  chat: social.chat,
  friends: social.friends,
  top: social.top,
  quests: social.quests,
  profile: prof.me,
  u: prof.user,
  wallet: prof.wallet,
  settings: prof.settings,
  ranks: prof.ranks,
  admin: prof.admin,
  login: login
};

const needAuth = new Set(["new", "my", "chats", "chat", "friends", "quests", "profile", "wallet", "settings", "admin"]);
let cleanup = null;

export const go = (path) => { location.hash = "#/" + path; };
export const refresh = () => router();

async function router() {
  const [name, ...rest] = (location.hash.replace(/^#\/?/, "").split("?")[0] || "feed").split("/");
  const view = routes[name] ? name : "feed";

  if (needAuth.has(view) && !session.loggedIn) {
    sessionStorage.setItem("after-login", location.hash);
    return go("login");
  }

  cleanup?.();
  cleanup = null;
  $$(".nav a").forEach((a) => a.classList.toggle("on", a.dataset.r === view || (view === "request" && a.dataset.r === "feed")));
  const el = $("#view");
  el.innerHTML = spinner();
  window.scrollTo(0, 0);

  try {
    cleanup = (await routes[view](el, rest.map(decodeURIComponent))) || null;
  } catch (e) {
    el.innerHTML = `<div class="empty"><span class="i">😕</span>${esc(e.message || "Ошибка")}<br><br><button class="btn ghost" id="retry">Повторить</button></div>`;
    $("#retry").onclick = router;
  }
}

export async function loadMe() {
  if (!session.loggedIn) { state.me = null; renderTop(); return null; }
  try { state.me = await get("/api/me"); } catch { state.me = null; }
  renderTop();
  return state.me;
}

function renderTop() {
  const me = state.me;
  $("#topChips").innerHTML = me
    ? `<a class="chip gold" href="#/quests" title="Серия">🔥 ${me.streak}</a>
       <a class="chip" href="#/wallet" title="Бонусы">🎁 ${me.bonus}</a>
       <a class="chip ${me.pendingFriends ? "red" : "gray"}" href="#/profile">${me.rank.icon} ${esc(me.name)}</a>`
    : `<a class="btn sm" href="#/login">Войти</a>`;
}

export function setUnread(n) {
  state.unread = n;
  const d = $("#chatDot");
  d.textContent = n;
  d.classList.toggle("hidden", !n);
}

async function pollUnread() {
  if (!session.loggedIn || document.hidden) return;
  try {
    const list = await get("/api/chats");
    setUnread(list.reduce((s, c) => s + c.unread, 0));
  } catch { /* offline */ }
}

/** Ежедневная отметка: серия + бонусы. Показывается один раз в день. */
async function dailyCheckIn() {
  if (!state.me || state.me.checkedInToday) return;
  try {
    const r = await post("/api/me/checkin");
    if (!r.already) {
      let msg = `🔥 Серия ${r.streak} ${r.streak === 1 ? "день" : "дн."}! +${r.points} очков сезона`;
      if (r.bonus) msg += `, +${r.bonus} бонусов`;
      toast(msg);
      if (r.gift) setTimeout(() => toast("🎁 " + r.gift), 3400);
      await loadMe();
    }
  } catch { /* ignore */ }
}

async function login(el) {
  let mode = "login";
  el.innerHTML = `
    <div class="center" style="margin:24px 0 8px"><img src="/icon-192.png" width="72" height="72" alt="" style="border-radius:18px"></div>
    <h1 class="center">Komek — помощь рядом</h1>
    <p class="center muted">Помогайте соседям, растите в рейтинге, зарабатывайте на услугах</p>
    <div class="card" style="margin-top:16px">
      <div class="seg"><button data-m="login" class="on">Вход</button><button data-m="register">Регистрация</button></div>
      <form id="authForm">
        <label class="f">Имя пользователя</label>
        <input name="name" autocomplete="username" required minlength="3" maxlength="20">
        <label class="f">Пароль</label>
        <input name="password" type="password" autocomplete="current-password" required minlength="6">
        <div id="agree" class="hidden">
          <label class="check"><input type="checkbox" name="agreeTerms"> <span>Мне есть 18 лет, я принимаю <a href="/terms.html" target="_blank">Условия использования</a></span></label>
          <label class="check"><input type="checkbox" name="agreePd"> <span>Согласен(на) на обработку персональных данных по <a href="/privacy.html" target="_blank">Политике конфиденциальности</a></span></label>
          <p class="muted">🎁 За регистрацию — 200 бонусов на продвижение заявок</p>
        </div>
        <button class="btn block" style="margin-top:14px">Войти</button>
      </form>
    </div>
    <p class="center muted" style="margin-top:16px"><a href="/privacy.html">Конфиденциальность</a> · <a href="/terms.html">Условия</a></p>`;

  const form = $("#authForm", el);
  $$(".seg button", el).forEach((b) => b.onclick = () => {
    mode = b.dataset.m;
    $$(".seg button", el).forEach((x) => x.classList.toggle("on", x === b));
    $("#agree", el).classList.toggle("hidden", mode !== "register");
    form.querySelector("button.btn").textContent = mode === "login" ? "Войти" : "Создать аккаунт";
    form.password.autocomplete = mode === "login" ? "current-password" : "new-password";
    form.password.minLength = mode === "login" ? 6 : 8;
  });

  form.onsubmit = (e) => {
    e.preventDefault();
    busy(form.querySelector("button.btn"), async () => {
      const body = { name: form.name.value, password: form.password.value, agreeTerms: form.agreeTerms.checked, agreePd: form.agreePd.checked };
      const r = await post(`/api/auth/${mode}`, body);
      session.set(r.token);
      await loadMe();
      await dailyCheckIn();
      const back = sessionStorage.getItem("after-login");
      sessionStorage.removeItem("after-login");
      location.hash = back && !back.includes("login") ? back : "#/feed";
    });
  };
}

export async function logout() {
  try { await post("/api/auth/logout"); } catch { /* ignore */ }
  session.set("");
  state.me = null;
  renderTop();
  setUnread(0);
  go("feed");
}

window.addEventListener("auth-lost", () => { state.me = null; renderTop(); toast("Сессия истекла — войдите снова"); });
window.addEventListener("hashchange", router);
document.addEventListener("click", (e) => {
  const b = e.target.closest("[data-back]");
  if (b && history.length > 1) { e.preventDefault(); history.back(); }
});

(async function start() {
  state.config = await get("/api/config").catch(() => null);
  await loadMe();
  router();
  dailyCheckIn();
  pollUnread();
  setInterval(pollUnread, 30000);
  document.addEventListener("visibilitychange", () => { if (!document.hidden) { pollUnread(); dailyCheckIn(); } });
  if ("serviceWorker" in navigator) navigator.serviceWorker.register("/sw.js").catch(() => {});
})();
