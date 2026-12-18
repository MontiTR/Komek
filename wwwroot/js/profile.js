import { get, post, put, del } from "./api.js";
import { $, $$, esc, money, fmt, toast, empty, busy, initial, confirmBox, formBox } from "./ui.js";
import { state, go, loadMe, logout } from "./app.js";

const badges = (list) => list.length
  ? `<div class="chips">${list.map((b) => `<span class="chip gold" title="${esc(b.title)}">${b.icon} ${esc(b.title)}</span>`).join("")}</div>`
  : `<p class="muted">Пока нет бейджей — выполняйте заявки и квесты</p>`;

function perks(r) {
  return `<ul class="perks">
    <li>📋 До <b>${r.maxTasks}</b> заявок в работе одновременно</li>
    <li>📝 До <b>${r.maxRequests}</b> своих активных заявок</li>
    <li>${r.canPaid ? "✅" : "🔒"} Платные заявки ${r.canPaid ? "доступны" : "— с ранга «Помощник»"}</li>
    <li>${r.canHomeVisit ? "✅" : "🔒"} Визиты домой ${r.canHomeVisit ? "(при подтверждённом профиле ✓)" : "— с ранга «Помощник» + ✓"}</li>
    <li>🚀 Скидка на продвижение: <b>${r.boostDiscount}%</b></li>
    <li>💸 Комиссия с платных заявок: <b>${r.commissionPct}%</b></li>
    <li>⬆️ Приоритет ваших заявок в ленте: <b>+${r.feedPriority}</b></li>
    ${r.monthlyBonus ? `<li>🎁 Ежемесячный подарок: <b>${r.monthlyBonus}</b> бонусов</li>` : ""}
  </ul>`;
}

export async function me(el) {
  const m = await loadMe();
  if (!m) return go("login");
  const nextMin = m.next ? m.reputation + m.next.need : m.reputation;
  const pct = m.next ? Math.max(4, Math.round(((m.reputation - Math.max(m.rank.minRep, 0)) / Math.max(1, nextMin - Math.max(m.rank.minRep, 0))) * 100)) : 100;

  el.innerHTML = `
    <div class="card">
      <div class="row"><span class="avatar">${initial(m.name)}</span>
        <div class="grow"><h2 style="margin:0">${esc(m.name)} ${m.verified ? "✓" : ""}</h2>
        <div class="muted">${m.rank.icon} ${esc(m.rank.title)}${m.city ? " · 📍 " + esc(m.city) : ""}</div></div></div>
      ${m.bio ? `<p>${esc(m.bio)}</p>` : ""}
      <div class="muted small" style="margin-top:10px">${m.next ? `До «${m.next.icon} ${esc(m.next.title)}» — ещё ${m.next.need} репутации` : "Максимальный ранг 👑"}</div>
      <div class="bar"><i style="width:${pct}%"></i></div>
      <div class="stats">
        <div class="stat"><b>${m.reputation}</b><span>репутация</span></div>
        <div class="stat"><b>🔥${m.streak}</b><span>серия</span></div>
        <div class="stat"><b>${m.bonus}</b><span>бонусы</span></div>
        <div class="stat"><b>${Number(m.balance).toLocaleString("ru-RU")}</b><span>баланс ₸</span></div>
      </div>
    </div>
    <h2>Привилегии ранга</h2><div class="card">${perks(m.rank)}<a href="#/ranks">Все ранги и как расти →</a></div>
    <h2>Бейджи</h2><div class="card">${badges(m.badges)}</div>
    <h2>Меню</h2>
    <div class="card menu">
      <a href="#/quests"><span class="i">🎯</span>Квесты и серия<span class="arrow">›</span></a>
      <a href="#/top"><span class="i">🏆</span>Рейтинг и сезон<span class="arrow">›</span></a>
      <a href="#/friends"><span class="i">👥</span>Друзья ${m.pendingFriends ? `<span class="chip red">${m.pendingFriends}</span>` : ""}<span class="arrow">›</span></a>
      <a href="#/wallet"><span class="i">💳</span>Кошелёк и бонусы<span class="arrow">›</span></a>
      <a href="#/settings"><span class="i">⚙️</span>Профиль и аккаунт<span class="arrow">›</span></a>
      <a href="/terms.html"><span class="i">📄</span>Условия использования<span class="arrow">›</span></a>
      <a href="/privacy.html"><span class="i">🔐</span>Политика конфиденциальности<span class="arrow">›</span></a>
      ${m.isAdmin ? `<a href="#/admin"><span class="i">🛠️</span>Модерация<span class="arrow">›</span></a>` : ""}
      <button id="logout"><span class="i">🚪</span>Выйти</button>
    </div>`;
  $("#logout", el).onclick = logout;
}

export async function user(el, [name]) {
  const p = await get("/api/profile/" + encodeURIComponent(name));
  const me = state.me;
  el.innerHTML = `<p><a href="#/feed" data-back>← Назад</a></p>
    <div class="card">
      <div class="row"><span class="avatar">${initial(p.name)}</span>
        <div class="grow"><h2 style="margin:0">${esc(p.name)} ${p.verified ? "✓" : ""}</h2>
        <div class="muted">${p.rankIcon} ${esc(p.rank)}${p.city ? " · 📍 " + esc(p.city) : ""}</div></div></div>
      ${p.bio ? `<p>${esc(p.bio)}</p>` : ""}
      <div class="stats">
        <div class="stat"><b>${p.reputation}</b><span>репутация</span></div>
        <div class="stat"><b>${p.doneCount}</b><span>помог(ла)</span></div>
        <div class="stat"><b>${p.rating || "—"}</b><span>★ (${p.ratingCount})</span></div>
        <div class="stat"><b>🔥${p.streak}</b><span>серия</span></div>
      </div>
      ${me && me.name !== p.name ? `<div class="actions"><button class="btn ghost" id="friend">👥 Добавить в друзья</button></div>` : ""}
      ${me?.isAdmin ? `<div class="actions"><button class="btn light" id="verify">${p.verified ? "Снять ✓" : "Подтвердить ✓"}</button></div>` : ""}
    </div>
    <h2>Бейджи</h2><div class="card">${badges(p.badges)}</div>
    <p class="muted center">С нами с ${new Date(p.created).toLocaleDateString("ru-RU")}</p>`;
  $("#friend", el)?.addEventListener("click", (e) => busy(e.target, async () => {
    const r = await post("/api/friends/" + encodeURIComponent(p.name));
    toast(r.status === "accepted" ? "Теперь вы друзья!" : "Заявка в друзья отправлена");
  }));
  $("#verify", el)?.addEventListener("click", (e) => busy(e.target, async () => { await post("/api/admin/verify/" + encodeURIComponent(p.name)); user(el, [name]); }));
}

export async function ranks(el) {
  const cfg = state.config;
  const my = state.me?.rank?.code;
  el.innerHTML = `<p><a href="#/profile" data-back>← Профиль</a></p><h1>Ранги и привилегии</h1>
    <p class="muted">Репутация растёт на +1 за каждую подтверждённую заявку (не больше ${cfg.rules.weekRepCap} в неделю; одна пара людей — раз в ${cfg.rules.pairDays} дней). Штрафы: отказ −${cfg.rules.releasePenalty}, брошенная заявка −${cfg.rules.abandonPenalty}, проигранный спор −${cfg.rules.lostDisputePenalty}.</p>
    <div class="card" style="overflow-x:auto"><table class="ranks">
      <tr><th>Ранг</th><th>Реп.</th><th>Задач</th><th>Заявок</th><th>Скидка</th><th>Комиссия</th><th>Платные</th></tr>
      ${cfg.ranks.map((r) => `<tr class="${r.code === my ? "me" : ""}"><td>${r.icon} ${esc(r.title)}</td><td>${r.minRep < 0 ? "<0" : r.minRep + "+"}</td>
        <td>${r.maxTasks}</td><td>${r.maxRequests}</td><td>${r.boostDiscount}%</td><td>${r.commissionPct}%</td><td>${r.canPaid ? "✅" : "—"}</td></tr>`).join("")}
    </table></div>
    <h2>Как растёт ценность</h2>
    <div class="card"><ul class="perks">
      <li>🤝 <b>Помощник</b>: платные заявки, визиты домой, скидка 10% на продвижение</li>
      <li>🛡️ <b>Надёжный</b>: 3 задачи одновременно, ваши заявки выше в ленте</li>
      <li>🦸 <b>Герой</b>: 200 бонусов каждый месяц, комиссия всего 8%</li>
      <li>👑 <b>Легенда</b>: 500 бонусов в месяц, скидка 50%, комиссия 5%</li>
    </ul></div>`;
}

export async function wallet(el) {
  const w = await get("/api/wallet");
  const kinds = { earning: "💰 Заработок", withdraw: "🏦 Вывод", bonus: "🎁 Бонус", boost: "🚀 Продвижение" };
  el.innerHTML = `<p><a href="#/profile" data-back>← Профиль</a></p><h1>Кошелёк</h1>
    <div class="card hero"><div class="row between">
      <div><div class="muted">Баланс (заработок)</div><b style="font-size:26px">${money(w.balance)}</b></div>
      <div style="text-align:right"><div class="muted">Бонусы</div><b style="font-size:20px">🎁 ${w.bonus}</b></div></div>
      <p class="muted small">Комиссия сервиса на вашем ранге: ${w.commission}%. Бонусы тратятся на продвижение заявок и не выводятся.</p>
      <button class="btn gold sm" id="wd" ${w.balance < (state.config?.rules.minWithdraw || 1000) ? "disabled" : ""}>Вывести</button>
    </div>
    <h2>История</h2>
    <div class="card">${w.txs.length ? w.txs.map((t) => `<div class="list-item"><span class="grow">${kinds[t.kind] || t.kind}<br><span class="muted small">${esc(t.note)} · ${fmt(t.created)}</span></span>
      <span style="text-align:right"><b style="color:${t.amount > 0 ? "var(--brand)" : "var(--text)"}">${t.amount > 0 ? "+" : ""}${t.currency === "BONUS" ? t.amount + " 🎁" : money(t.amount)}</b>
      ${t.status !== "done" ? `<br><span class="chip ${t.status === "pending" ? "gold" : "red"}">${t.status === "pending" ? "в обработке" : "отклонено"}</span>` : ""}</span></div>`).join("")
      : empty("🧾", "Операций пока нет")}</div>`;
  $("#wd", el).onclick = async () => {
    const f = await formBox("Вывод средств", [
      { name: "amount", label: "Сумма, ₸", type: "number", value: w.balance },
      { name: "details", label: "Номер телефона Kaspi или IBAN", placeholder: "+7 7__ ___ __ __" }], "Отправить заявку");
    if (!f) return;
    busy(null, async () => { await post("/api/wallet/withdraw", { amount: +f.amount, details: f.details }); toast("Заявка на вывод принята, обработка до 3 рабочих дней"); wallet(el); });
  };
}

export async function settings(el) {
  const m = state.me;
  el.innerHTML = `<p><a href="#/profile" data-back>← Профиль</a></p><h1>Профиль и аккаунт</h1>
    <form id="pf" class="card">
      <label class="f">Город</label><input name="city" maxlength="40" value="${esc(m.city)}" placeholder="Алматы">
      <label class="f">О себе</label><textarea name="bio" maxlength="300" placeholder="Чем можете помочь, когда свободны">${esc(m.bio)}</textarea>
      <button class="btn block" style="margin-top:12px">Сохранить</button>
    </form>
    <h2>Подтверждение профиля ✓</h2>
    <div class="card"><p class="muted">Галочка нужна для заявок с визитом домой. Чтобы получить её, напишите в поддержку со своего имени пользователя: администратор проверит документ по видеосвязи. Копии документов мы не храним.</p>
      <p>${m.verified ? "✅ Профиль подтверждён" : "⏳ Не подтверждён"}</p></div>
    <h2>Удаление аккаунта</h2>
    <div class="card"><p class="muted">Будут удалены профиль, сессии, друзья, сообщения, бейджи и очки. Контакты и тексты ваших заявок будут стёрты. Платёжные записи храним обезличенно столько, сколько требует закон. Действие необратимо.</p>
      <button class="btn danger block" id="delAcc">Удалить аккаунт навсегда</button></div>`;
  $("#pf", el).onsubmit = (e) => {
    e.preventDefault();
    busy(e.target.querySelector("button"), async () => { await put("/api/profile", Object.fromEntries(new FormData(e.target))); await loadMe(); toast("Сохранено"); });
  };
  $("#delAcc", el).onclick = () => deleteAccountFlow();
}

export async function deleteAccountFlow() {
  if (!(await confirmBox("Удалить аккаунт и все данные? Это нельзя отменить.", "Продолжить", true))) return;
  const f = await formBox("Подтвердите паролем", [{ name: "password", label: "Пароль", type: "password" }], "Удалить навсегда");
  if (!f) return;
  busy(null, async () => {
    await del("/api/me", { password: f.password });
    toast("Аккаунт удалён");
    await logout();
  });
}

export async function admin(el) {
  const [s, queue, wds] = await Promise.all([get("/api/admin/stats"), get("/api/admin/queue"), get("/api/admin/withdrawals")]);
  el.innerHTML = `<h1>Модерация</h1>
    <div class="card"><div class="stats">
      <div class="stat"><b>${s.users}</b><span>польз.</span></div><div class="stat"><b>${s.activeWeek}</b><span>WAU</span></div>
      <div class="stat"><b>${s.open}</b><span>открыто</span></div><div class="stat"><b>${s.done}</b><span>готово</span></div>
      <div class="stat"><b>${s.newUsersWeek}</b><span>новых/нед</span></div><div class="stat"><b>${s.paid}</b><span>платных</span></div>
      <div class="stat"><b>${money(s.revenueBoost)}</b><span>продвижение</span></div><div class="stat"><b>${money(s.gmv)}</b><span>GMV</span></div>
    </div></div>
    <h2>Споры и жалобы (${queue.length})</h2>
    ${queue.length ? queue.map((r) => `<div class="card"><b>#${r.id} ${esc(r.need.slice(0, 80))}</b>
      <p class="muted">${esc(r.owner)} → ${esc(r.volunteer || "—")} · ${r.status}${r.disputeReason ? " · " + esc(r.disputeReason) : ""}</p>
      <div class="actions"><a class="btn sm light" href="#/request/${r.id}">Открыть</a>
      ${r.volunteer ? `<button class="btn sm" data-res="${r.id}/volunteer">Прав исполнитель</button>` : ""}
      <button class="btn sm danger" data-res="${r.id}/owner">Закрыть в пользу заказчика</button></div></div>`).join("") : empty("✅", "Очередь пуста")}
    <h2>Выводы (${wds.length})</h2>
    ${wds.map((t) => `<div class="card row between"><span>#${t.id} · ${money(-t.amount)}<br><span class="muted">${esc(t.note)}</span></span>
      <span><button class="btn sm" data-wd="${t.id}/approve">Выплачено</button> <button class="btn sm danger" data-wd="${t.id}/reject">Отклонить</button></span></div>`).join("") || empty("💤", "Нет заявок на вывод")}`;
  $$("[data-res]", el).forEach((b) => b.onclick = () => busy(b, async () => { await post("/api/admin/requests/" + b.dataset.res.replace("/", "/resolve/")); admin(el); }));
  $$("[data-wd]", el).forEach((b) => b.onclick = () => busy(b, async () => { await post("/api/admin/withdrawals/" + b.dataset.wd); admin(el); }));
}

