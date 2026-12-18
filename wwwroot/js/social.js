import { get, post, del } from "./api.js";
import { $, $$, esc, ago, fmt, money, toast, empty, busy, initial } from "./ui.js";
import { state, go, setUnread, loadMe } from "./app.js";

export async function chats(el) {
  const list = await get("/api/chats");
  setUnread(list.reduce((s, c) => s + c.unread, 0));
  el.innerHTML = `<div class="row between"><h1>Чаты</h1><a class="btn sm ghost" href="#/friends">👥 Друзья</a></div>
    <div class="card">${list.length ? list.map((c) => `
      <a class="list-item" href="#/chat/${encodeURIComponent(c.key)}" style="color:inherit">
        <span class="avatar sm" ${c.key.startsWith("r:") ? `style="background:var(--blue)"` : ""}>${c.key.startsWith("r:") ? "📋" : initial(c.title)}</span>
        <span class="grow"><b>${esc(c.title)}</b><br><span class="muted">${esc(c.last || c.sub)}</span></span>
        <span class="center">${c.lastAt ? `<span class="muted small">${ago(c.lastAt)}</span><br>` : ""}${c.unread ? `<span class="chip red">${c.unread}</span>` : ""}</span>
      </a>`).join("") : empty("💬", "Чаты появятся, когда вы возьмёте заявку или добавите друзей")}</div>`;
}

export async function chat(el, [key]) {
  let lastId = 0;
  el.innerHTML = `<p><a href="#/chats" data-back>← Чаты</a></p>
    <div class="chat" id="msgs"></div>
    <form class="composer" id="send"><input name="text" placeholder="Сообщение…" maxlength="1000" autocomplete="off"><button class="btn">➤</button></form>`;
  const box = $("#msgs", el);

  const load = async () => {
    const msgs = await get(`/api/chats/${encodeURIComponent(key)}/messages?after=${lastId}`);
    if (!msgs.length) { if (!lastId) box.innerHTML = empty("👋", "Напишите первое сообщение"); return; }
    if (!lastId) box.innerHTML = "";
    box.insertAdjacentHTML("beforeend", msgs.map((m) => `<div class="msg ${m.system ? "sys" : m.mine ? "mine" : ""}">
      ${!m.mine && !m.system ? `<b class="small">${esc(m.from)}</b><br>` : ""}${esc(m.text)}<time>${fmt(m.created)}</time></div>`).join(""));
    lastId = msgs[msgs.length - 1].id;
    window.scrollTo(0, document.body.scrollHeight);
  };

  await load();
  const f = $("#send", el);
  f.onsubmit = (e) => {
    e.preventDefault();
    const text = f.text.value.trim();
    if (!text) return;
    busy(f.querySelector("button"), async () => { await post(`/api/chats/${encodeURIComponent(key)}/messages`, { text }); f.text.value = ""; await load(); });
  };
  const t = setInterval(() => !document.hidden && load().catch(() => {}), 4000);
  return () => clearInterval(t);
}

export async function friends(el) {
  const d = await get("/api/friends");
  const row = (u, extra) => `<div class="list-item">
      <a class="row grow" href="#/u/${encodeURIComponent(u.name)}" style="color:inherit"><span class="avatar sm">${initial(u.name)}</span>
      <span class="grow"><b>${esc(u.name)}${u.verified ? " ✓" : ""}</b> ${u.online ? `<span class="chip small">онлайн</span>` : ""}<br>
      <span class="muted">${u.rankIcon} ${esc(u.rank)}${u.city ? " · " + esc(u.city) : ""} · 🔥 ${u.streak}</span></span></a>${extra}</div>`;

  el.innerHTML = `<h1>Друзья</h1>
    <form id="add" class="row"><input name="name" placeholder="Имя пользователя" required><button class="btn">Добавить</button></form>
    <p class="muted">Друзьям можно писать в личные сообщения и соревноваться в рейтинге.</p>
    ${d.incoming.length ? `<h2>Заявки в друзья</h2><div class="card">${d.incoming.map((u) => row(u,
      `<button class="btn sm" data-acc="${esc(u.name)}">Принять</button><button class="btn sm light" data-rm="${esc(u.name)}">✕</button>`)).join("")}</div>` : ""}
    <h2>Мои друзья (${d.friends.length})</h2>
    <div class="card">${d.friends.length ? d.friends.map((u) => row(u,
      `<a class="btn sm ghost" href="#/chat/${encodeURIComponent(u.chat)}">💬</a>`)).join("") : empty("👥", "Добавьте соседей, с которыми помогали друг другу")}</div>
    ${d.outgoing.length ? `<h2>Отправленные</h2><div class="card">${d.outgoing.map((u) => row(u, `<button class="btn sm light" data-rm="${esc(u.name)}">Отозвать</button>`)).join("")}</div>` : ""}`;

  const reload = () => friends(el);
  $("#add", el).onsubmit = (e) => {
    e.preventDefault();
    busy(e.target.querySelector("button"), async () => {
      const r = await post("/api/friends/" + encodeURIComponent(e.target.name.value.trim()));
      toast(r.status === "accepted" ? "Теперь вы друзья!" : "Заявка отправлена");
      reload();
    });
  };
  $$("[data-acc]", el).forEach((b) => b.onclick = () => busy(b, async () => { await post("/api/friends/" + encodeURIComponent(b.dataset.acc)); toast("Теперь вы друзья!"); loadMe(); reload(); }));
  $$("[data-rm]", el).forEach((b) => b.onclick = () => busy(b, async () => { await del("/api/friends/" + encodeURIComponent(b.dataset.rm)); reload(); }));
}

export async function top(el, [period = "week"]) {
  const me = state.me;
  const city = new URLSearchParams(location.hash.split("?")[1] || "").get("city") || "";
  const d = await get(`/api/leaderboard?period=${period}&city=${encodeURIComponent(city)}`);
  const days = Math.max(0, Math.ceil((new Date(d.seasonEnds) - Date.now()) / 86400000));
  const medal = (p) => (p === 1 ? "🥇" : p === 2 ? "🥈" : p === 3 ? "🥉" : p);

  el.innerHTML = `<h1>Рейтинг</h1>
    <div class="card hero">
      <b>🏆 Сезон ${esc(d.season)}</b> — до конца ${days} дн.
      <p class="muted">Призы топ-3: ${d.prizes.join(" / ")} 🎁 бонусов + бейдж сезона. Очки дают выполненные заявки, оценки 5★, квесты и ежедневная серия.</p>
    </div>
    <div class="seg" style="margin-top:12px">
      ${[["week", "Неделя"], ["season", "Сезон"], ["all", "Всё время"]].map(([k, v]) => `<button data-p="${k}" class="${k === period ? "on" : ""}">${v}</button>`).join("")}
    </div>
    ${me?.city ? `<div class="chips" style="margin:10px 0"><a class="filter ${!city ? "on" : ""}" href="#/top/${period}">Все города</a>
      <a class="filter ${city ? "on" : ""}" href="#/top/${period}?city=${encodeURIComponent(me.city)}">📍 ${esc(me.city)}</a></div>` : ""}
    <div class="card" style="margin-top:10px">${d.rows.length ? d.rows.map((r) => `
      <a class="list-item" href="#/u/${encodeURIComponent(r.name)}" style="color:inherit;${me && r.name === me.name ? "background:var(--brand-l);border-radius:10px" : ""}">
        <span class="place">${medal(r.place)}</span><span class="avatar sm">${initial(r.name)}</span>
        <span class="grow"><b>${esc(r.name)}${r.verified ? " ✓" : ""}</b><br><span class="muted">${r.rankIcon} ${esc(r.rank)}${r.city ? " · " + esc(r.city) : ""}</span></span>
        <b>${r.points}</b></a>`).join("") : empty("🏁", "Пока никто не набрал очков — начните первым!")}</div>`;

  $$("[data-p]", el).forEach((b) => b.onclick = () => go("top/" + b.dataset.p + (city ? "?city=" + encodeURIComponent(city) : "")));
}

export async function quests(el) {
  const d = await get("/api/quests");
  const me = state.me;
  el.innerHTML = `<h1>Квесты и серия</h1>
    <div class="card hero">
      <div class="row between"><div><b style="font-size:28px">🔥 ${d.streak}</b><div class="muted">дней подряд · рекорд ${me?.bestStreak ?? 0}</div></div>
      <div class="muted small" style="text-align:right">3 дня — 20 🎁<br>7 — 50 🎁 · 14 — 100 🎁<br>30 — 200 🎁 + бейдж</div></div>
      <p class="muted small">Заходите каждый день, чтобы не потерять серию. Каждый день серии даёт очки сезона.</p>
    </div>
    <div style="margin-top:12px">${d.quests.map((q) => {
      const pct = Math.min(100, Math.round((q.progress / q.goal) * 100));
      const ready = q.progress >= q.goal;
      return `<div class="card"><div class="row between"><b>${esc(q.title)}</b><span class="chip gray">${esc(q.period)}</span></div>
        <p class="muted">${esc(q.desc)} · награда ${q.reward} очков</p>
        <div class="row"><div class="bar grow"><i style="width:${pct}%"></i></div><span class="small">${Math.min(q.progress, q.goal)}/${q.goal}</span>
        ${q.claimed ? `<span class="chip">✓ Получено</span>` : ready ? `<button class="btn sm gold" data-q="${q.id}">Забрать</button>` : ""}</div></div>`;
    }).join("")}</div>`;
  $$("[data-q]", el).forEach((b) => b.onclick = () => busy(b, async () => { await post(`/api/quests/${b.dataset.q}/claim`); toast("Награда получена!"); quests(el); }));
}

