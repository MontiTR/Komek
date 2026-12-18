import { get, post, session } from "./api.js";
import { $, $$, esc, money, ago, fmt, CATS, STATUS, toast, sheet, confirmBox, formBox, empty, busy } from "./ui.js";
import { state, go, loadMe, refresh } from "./app.js";

const openRequest = (id) => (location.hash === "#/request/" + id ? refresh() : go("request/" + id));

const feedState = { kind: "", category: "", myCity: false };

function card(r) {
  const [st, stc] = STATUS[r.status] || [r.status, "gray"];
  return `<div class="card tap ${r.boosted ? "boost" : ""}" data-id="${r.id}">
    <div class="row between">
      <div class="chips">
        ${r.boosted ? `<span class="chip gold">🚀 В топе</span>` : ""}
        ${r.kind === "paid" ? `<span class="chip blue">💰 ${money(r.price)}</span>` : `<span class="chip">🤝 Взаимопомощь</span>`}
        ${r.homeVisit ? `<span class="chip violet">🏠 Визит</span>` : ""}
      </div>
      ${r.status !== "open" ? `<span class="chip ${stc}">${st}</span>` : ""}
    </div>
    <p class="need">${esc(r.need)}</p>
    <div class="row between muted small">
      <span>${CATS[r.category] || ""}${r.city ? " · 📍" + esc(r.city) : ""}</span>
      <span>${r.ownerRankIcon} ${esc(r.owner)}${r.ownerVerified ? " ✓" : ""} · ${ago(r.date)}</span>
    </div>
  </div>`;
}

function bindCards(el) {
  $$("[data-id]", el).forEach((c) => c.onclick = () => go("request/" + c.dataset.id));
}

export async function feed(el) {
  const me = state.me;
  el.innerHTML = `
    ${me ? `<div class="card hero" style="margin-bottom:12px">
      <div class="row between"><div><b>Привет, ${esc(me.name)}!</b><div class="muted">${me.rank.icon} ${esc(me.rank.title)} · ${me.reputation} репутации</div></div>
      <a class="btn sm gold" href="#/quests">Квесты</a></div>
      ${me.next ? `<div class="muted small" style="margin-top:8px">До ранга ${me.next.icon} ${esc(me.next.title)}: ещё ${me.next.need}</div>` : ""}
    </div>` : `<div class="card hero" style="margin-bottom:12px"><b>Соседи помогают соседям</b>
      <p class="muted">Просите о помощи бесплатно или заказывайте услуги. Помогайте и получайте ранги, бейджи и призы сезона.</p>
      <a class="btn gold sm" href="#/login">Присоединиться</a></div>`}
    <div class="seg" id="kind"><button data-k="">Все</button><button data-k="free">🤝 Даром</button><button data-k="paid">💰 Платно</button></div>
    <div class="scroll-x" id="cats" style="margin:10px 0">
      <span class="filter" data-c="">Все категории</span>
      ${Object.entries(CATS).map(([k, v]) => `<span class="filter" data-c="${k}">${v}</span>`).join("")}
    </div>
    ${me?.city ? `<label class="check" style="margin:0 0 10px"><input type="checkbox" id="myCity" ${feedState.myCity ? "checked" : ""}> <span>Только мой город (${esc(me.city)})</span></label>` : ""}
    <div id="list"></div>`;

  const load = async () => {
    $$("#kind button", el).forEach((b) => b.classList.toggle("on", b.dataset.k === feedState.kind));
    $$("#cats .filter", el).forEach((b) => b.classList.toggle("on", b.dataset.c === feedState.category));
    const q = new URLSearchParams({ filter: "open", kind: feedState.kind, category: feedState.category, city: feedState.myCity && me?.city ? me.city : "" });
    const list = await get("/api/requests?" + q);
    $("#list", el).innerHTML = list.length ? list.map(card).join("") : empty("🌿", "Пока нет открытых заявок. Станьте первым!");
    bindCards(el);
  };

  $$("#kind button", el).forEach((b) => b.onclick = () => { feedState.kind = b.dataset.k; load(); });
  $$("#cats .filter", el).forEach((b) => b.onclick = () => { feedState.category = b.dataset.c; load(); });
  $("#myCity", el)?.addEventListener("change", (e) => { feedState.myCity = e.target.checked; load(); });
  await load();

  const t = setInterval(() => !document.hidden && load().catch(() => {}), 60000);
  return () => clearInterval(t);
}

export async function mine(el) {
  let tab = "own";
  const list = await get("/api/requests?filter=mine");
  el.innerHTML = `<h1>Мои дела</h1>
    <div class="seg"><button data-t="own" class="on">Мои заявки</button><button data-t="help">Я помогаю</button></div>
    <div id="list" style="margin-top:12px"></div>`;
  const render = () => {
    const items = list.filter((r) => (tab === "own" ? r.mine : r.isVolunteer));
    $("#list", el).innerHTML = items.length ? items.map(card).join("")
      : tab === "own" ? empty("📝", "Вы ещё не создавали заявок") : empty("🤝", "Вы пока никому не помогаете — загляните в ленту");
    bindCards(el);
  };
  $$(".seg button", el).forEach((b) => b.onclick = () => { tab = b.dataset.t; $$(".seg button", el).forEach((x) => x.classList.toggle("on", x === b)); render(); });
  render();
}

export async function detail(el, [id]) {
  const r = await get("/api/requests/" + id);
  const me = state.me;
  const [st, stc] = STATUS[r.status] || [r.status, "gray"];
  const rules = state.config?.rules || {};
  const A = [];

  if (me) {
    if (r.status === "open" && !r.mine) A.push(`<button class="btn" data-a="take">🙋 Взять заявку</button>`);
    if (r.mine && r.status === "open") A.push(`<button class="btn gold" data-a="boost">🚀 Поднять в топ</button>`, `<button class="btn danger" data-a="cancel">Отменить</button>`);
    if (r.mine && r.status === "awaiting_payment") A.push(`<button class="btn" data-a="pay">💳 Оплатить ${money(r.price)}</button>`, `<button class="btn danger" data-a="cancel">Отменить</button>`);
    if (r.isVolunteer && r.status === "taken") A.push(`<button class="btn" data-a="claim">✅ Я выполнил(а)</button>`, `<button class="btn danger" data-a="release">Отказаться (−${rules.releasePenalty ?? 1} реп.)</button>`);
    if (r.mine && r.status === "claimed") A.push(`<button class="btn" data-a="confirm">👍 Подтвердить выполнение</button>`, `<button class="btn danger" data-a="dispute">Оспорить</button>`);
    if (r.mine && r.status === "done" && !r.rating && r.volunteer) A.push(`<button class="btn gold" data-a="rate">⭐ Оценить исполнителя</button>`);
    if (r.volunteer && (r.mine || r.isVolunteer)) A.push(`<button class="btn ghost" data-a="chat">💬 Чат по заявке</button>`);
    if (!r.mine) A.push(`<button class="btn light" data-a="report">⚑ Пожаловаться</button>`);
  } else {
    A.push(`<a class="btn" href="#/login">Войдите, чтобы помочь</a>`);
  }

  el.innerHTML = `
    <p><a href="#/feed" data-back>← Назад</a></p>
    <div class="card ${r.boosted ? "boost" : ""}">
      <div class="row between">
        <div class="chips">
          ${r.kind === "paid" ? `<span class="chip blue">💰 ${money(r.price)}</span>` : `<span class="chip">🤝 Взаимопомощь</span>`}
          ${r.homeVisit ? `<span class="chip violet">🏠 Визит домой</span>` : ""}
          ${r.boosted ? `<span class="chip gold">🚀 до ${fmt(r.boostedUntil)}</span>` : ""}
        </div>
        <span class="chip ${stc}">${st}</span>
      </div>
      <h2 style="margin-top:12px">${esc(r.name)}</h2>
      <p class="need full">${esc(r.need)}</p>
      <p class="muted">${CATS[r.category] || ""} ${r.city ? "· 📍 " + esc(r.city) : ""} · ${fmt(r.date)}</p>
      ${r.canSeeContacts ? `<div class="card" style="background:var(--bg)">
          ${r.phone ? `<p>📞 <a href="tel:${esc(r.phone)}">${esc(r.phone)}</a></p>` : ""}
          ${r.address ? `<p>📍 ${esc(r.address)}</p>` : ""}
          ${!r.phone && !r.address ? `<p class="muted">Контакты не указаны — договоритесь в чате</p>` : ""}
          ${r.kind === "paid" ? `<p class="muted">Оплата: ${{ pending: "ожидается", held: "зарезервирована 🔒", released: "переведена исполнителю", refunded: "возвращена" }[r.escrow] || "—"}</p>` : ""}
        </div>` : `<p class="muted">🔒 Телефон и адрес видны только исполнителю после того, как он возьмёт заявку.</p>`}
      ${r.disputeReason ? `<p class="chip red">Спор: ${esc(r.disputeReason)}</p>` : ""}
      <div class="list-item" style="margin-top:6px">
        <a class="row grow" href="#/u/${encodeURIComponent(r.owner)}"><span class="avatar sm">${esc(r.owner[0] || "?")}</span>
          <span><b>${esc(r.owner)}${r.ownerVerified ? " ✓" : ""}</b><br><span class="muted">${r.ownerRankIcon} ${esc(r.ownerRank)} · заказчик</span></span></a>
      </div>
      ${r.volunteer ? `<div class="list-item"><a class="row grow" href="#/u/${encodeURIComponent(r.volunteer)}"><span class="avatar sm" style="background:var(--blue)">${esc(r.volunteer[0])}</span>
          <span><b>${esc(r.volunteer)}</b><br><span class="muted">исполнитель · ${r.volunteerRep} реп.</span></span></a></div>` : ""}
      ${r.rating ? `<p>Оценка: ${"⭐".repeat(r.rating)} ${esc(r.review)}</p>` : ""}
      ${r.homeVisit && r.status === "open" && !r.mine ? `<p class="muted">🏠 Взять могут только проверенные (✓) пользователи с рангом «Помощник» и выше.</p>` : ""}
      ${r.kind === "paid" && r.status === "open" && !r.mine ? `<p class="muted">💰 Платные заявки доступны с ранга «Помощник». Деньги зарезервированы и поступят на ваш баланс после подтверждения.</p>` : ""}
      <div class="actions">${A.join("")}</div>
    </div>
    ${r.isVolunteer && r.status === "taken" ? `<p class="muted">Если не отметить выполнение за ${rules.takeHours ?? 24} ч, заявка вернётся в ленту, а вы потеряете ${rules.abandonPenalty ?? 2} репутации.</p>` : ""}
    ${r.mine && r.status === "claimed" ? `<p class="muted">Если не подтвердить за ${rules.confirmHours ?? 72} ч, заявка закроется автоматически.</p>` : ""}`;

  const act = (a, body, msg) => post(`/api/requests/${r.id}/${a}`, body).then(() => { if (msg) toast(msg); return detail(el, [id]); });

  const handlers = {
    take: () => act("take", {}, "Заявка ваша! Свяжитесь с заказчиком"),
    release: async () => (await confirmBox("Отказаться от заявки? Вы потеряете репутацию.", "Отказаться", true)) && act("release"),
    claim: () => act("claim", {}, "Ждём подтверждения заказчика"),
    confirm: async () => { await act("confirm", {}, "Спасибо! Заявка закрыта"); loadMe(); },
    cancel: async () => (await confirmBox("Отменить заявку?", "Отменить", true)) && act("cancel", {}, "Заявка отменена"),
    report: async () => (await confirmBox("Пожаловаться на заявку модератору?", "Пожаловаться")) && act("report", {}, "Жалоба отправлена"),
    chat: () => go("chat/" + encodeURIComponent("r:" + r.id)),
    dispute: async () => { const f = await formBox("Причина спора", [{ name: "reason", label: "Что пошло не так?", type: "textarea" }], "Оспорить"); if (f) await act("dispute", f, "Спор открыт — модератор рассмотрит его"); },
    rate: () => rateSheet(r, () => detail(el, [id])),
    boost: () => boostSheet(r.id),
    pay: async () => { const p = await post(`/api/requests/${r.id}/pay`); if (p.payUrl) location.href = p.payUrl; }
  };

  $$("[data-a]", el).forEach((b) => b.onclick = () => busy(b, handlers[b.dataset.a]));
}

function rateSheet(r, done) {
  let stars = 5;
  const s = sheet(`<h3>Оцените ${esc(r.volunteer)}</h3>
    <div class="stars center">${[1, 2, 3, 4, 5].map((i) => `<button data-s="${i}" class="on">⭐</button>`).join("")}</div>
    <label class="f">Отзыв (необязательно)</label><textarea id="rv" maxlength="200"></textarea>
    <div class="actions"><button class="btn" id="send">Отправить</button></div>`);
  $$("[data-s]", s.el).forEach((b) => b.onclick = () => { stars = +b.dataset.s; $$("[data-s]", s.el).forEach((x) => x.classList.toggle("on", +x.dataset.s <= stars)); });
  $("#send", s.el).onclick = (e) => busy(e.target, async () => {
    await post(`/api/requests/${r.id}/rate`, { stars, text: $("#rv", s.el).value });
    s.close();
    toast("Спасибо за оценку!");
    done();
  });
}

export async function boostSheet(id) {
  const p = await get("/api/boost/prices");
  let plan = p.plans[0].code;
  const s = sheet(`<h3>🚀 Продвижение заявки</h3>
    <p class="muted">Заявка закрепится в верхней части ленты и будет подсвечена. ${p.discount ? `Ваша скидка ранга: <b>−${p.discount}%</b>` : "Повышайте ранг — получите скидку до 50%."}</p>
    <div class="stack" id="plans">${p.plans.map((x) => `<label class="card row between tap" data-p="${x.code}">
      <span><b>${esc(x.title)}</b><br><span class="muted">${x.hours} ч в топе</span></span>
      <span>${x.price !== x.basePrice ? `<s class="muted">${money(x.basePrice)}</s> ` : ""}<b>${money(x.price)}</b></span></label>`).join("")}</div>
    ${p.bonus ? `<label class="check"><input type="checkbox" id="useBonus" checked> <span>Списать бонусы (доступно ${p.bonus})</span></label>` : ""}
    <div class="actions"><button class="btn light" data-close>Позже</button><button class="btn gold" id="buy">Продвинуть</button></div>
    <p class="muted small">Оплата проходит через платёжного провайдера. Бонусы покрывают всю сумму или её часть.</p>`);
  const sel = () => $$("[data-p]", s.el).forEach((c) => c.style.borderColor = c.dataset.p === plan ? "var(--gold)" : "");
  $$("[data-p]", s.el).forEach((c) => c.onclick = () => { plan = c.dataset.p; sel(); });
  sel();
  $("#buy", s.el).onclick = (e) => busy(e.target, async () => {
    const r = await post(`/api/requests/${id}/boost`, { plan, useBonus: !!$("#useBonus", s.el)?.checked });
    s.close();
    if (r.payUrl) location.href = r.payUrl;
    else { toast("🚀 Заявка в топе!"); loadMe(); openRequest(id); }
  });
}

export async function create(el) {
  const me = state.me;
  const rank = me.rank;
  const rules = state.config?.rules || { minPrice: 500, maxPrice: 200000 };
  let kind = "free";
  el.innerHTML = `<h1>Новая заявка</h1>
    <div class="seg"><button data-k="free" class="on">🤝 Нужна помощь (бесплатно)</button><button data-k="paid">💰 Заказать услугу</button></div>
    <p class="muted" id="kindHint"></p>
    <form id="f">
      <div id="priceBox" class="hidden"><label class="f">Цена для исполнителя, ₸</label>
        <input name="price" type="number" inputmode="numeric" min="${rules.minPrice}" max="${rules.maxPrice}" placeholder="например, 3000"></div>
      <label class="f">Что нужно сделать?</label>
      <textarea name="need" required minlength="10" maxlength="1000" placeholder="Опишите задачу: что, где, когда"></textarea>
      <label class="f">Категория</label>
      <select name="category">${Object.entries(CATS).map(([k, v]) => `<option value="${k}">${v}</option>`).join("")}</select>
      <label class="f">Как к вам обращаться</label><input name="name" required maxlength="50" value="${esc(me.name)}">
      <label class="f">Город</label><input name="city" maxlength="40" value="${esc(me.city)}" placeholder="Алматы">
      <label class="f">Телефон (увидит только исполнитель)</label><input name="phone" type="tel" maxlength="30" placeholder="+7 7__ ___ __ __">
      <label class="f">Адрес (увидит только исполнитель)</label><input name="address" maxlength="120">
      <label class="check"><input type="checkbox" name="homeVisit"> <span>🏠 Нужен визит домой — возьмут только проверенные ✓ пользователи</span></label>
      <button class="btn block" style="margin-top:10px">Опубликовать</button>
      <p class="muted center">Активных заявок на вашем ранге (${rank.icon} ${esc(rank.title)}): до ${rank.maxRequests}</p>
    </form>`;

  const hint = $("#kindHint", el);
  const setKind = (k) => {
    kind = k;
    $$(".seg button", el).forEach((b) => b.classList.toggle("on", b.dataset.k === k));
    $("#priceBox", el).classList.toggle("hidden", k !== "paid");
    hint.textContent = k === "paid"
      ? "Деньги резервируются при публикации и переводятся исполнителю только после вашего подтверждения. Если заявку отменить до начала работы — вернём оплату."
      : "Взаимопомощь без денег: исполнители получают репутацию, очки сезона и бейджи.";
  };
  $$(".seg button", el).forEach((b) => b.onclick = () => setKind(b.dataset.k));
  setKind("free");

  const f = $("#f", el);
  f.onsubmit = (e) => {
    e.preventDefault();
    busy(f.querySelector("button.btn"), async () => {
      const d = Object.fromEntries(new FormData(f));
      const r = await post("/api/requests", { ...d, homeVisit: f.homeVisit.checked, kind, price: kind === "paid" ? +d.price || 0 : 0 });
      if (r.payUrl) { location.href = r.payUrl; return; }
      toast("Заявка опубликована!");
      go("request/" + r.id);
      setTimeout(async () => { if (await confirmBox("Поднять заявку в топ, чтобы помогли быстрее?", "Посмотреть тарифы")) boostSheet(r.id); }, 600);
    });
  };
}

