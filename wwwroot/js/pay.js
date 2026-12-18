// Страница тестового платёжного шлюза (PAYMENT_PROVIDER=mock).
// С реальным провайдером пользователь уходит на страницу Kaspi/FreedomPay/Stripe, а этот файл не используется.
import { get, post } from "./api.js";
import { $, esc, money, busy } from "./ui.js";

const q = new URLSearchParams(location.search);
const id = q.get("id");
const back = q.get("return") || "/";
const safeBack = back.startsWith("/") && !back.startsWith("//") ? back : "/";
const view = $("#view");

try {
  const p = await get("/api/payments/" + encodeURIComponent(id));
  const what = p.purpose === "boost" ? "Продвижение заявки" : "Резерв оплаты исполнителю";
  view.innerHTML = `
    <div class="card">
      <span class="chip gold">ТЕСТОВЫЙ РЕЖИМ — деньги не списываются</span>
      <h1 style="margin-top:12px">${esc(what)}</h1>
      <p class="muted">Заявка #${p.requestId}</p>
      ${p.bonusUsed ? `<p>Списано бонусами: ${p.bonusUsed}</p>` : ""}
      <h2>К оплате: ${money(p.amount)}</h2>
      <p class="muted">Статус: ${esc(p.status)}</p>
      ${p.status === "pending" ? `<div class="actions"><button class="btn light" id="no">Отмена</button><button class="btn" id="yes">Оплатить</button></div>`
        : `<a class="btn block" href="${esc(safeBack)}">Вернуться в Komek</a>`}
    </div>`;
  const pay = (success) => (e) => busy(e.target, async () => {
    await post(`/api/payments/${encodeURIComponent(id)}/mock-confirm`, { success });
    location.replace(safeBack);
  });
  $("#yes")?.addEventListener("click", pay(true));
  $("#no")?.addEventListener("click", pay(false));
} catch (e) {
  view.innerHTML = `<div class="card"><p>${esc(e.message)}</p><a class="btn" href="/">На главную</a></div>`;
}
