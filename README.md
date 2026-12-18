# Komek (HelpApp): соседская взаимопомощь и услуги

## Архитектура
- **Бэкенд**: ASP.NET Core 8 Minimal API, EF Core + SQLite (WAL, авто-миграция при старте), JWT со ссылкой на сессию в БД (выход и удаление аккаунта отзывают токены).
- **Домен**: `Services/HelpService` (заявки, споры, эскроу), `Gamification` (серии, квесты, сезоны, бейджи), `Payments` (`IPaymentProvider`, mock → Kaspi/FreedomPay/Stripe), `Rules` (ранги и привилегии).
- **Инфраструктура**: `/health`, CORS из env, rate limiting (общий, `auth`, `chat`), заголовки безопасности и CSP, фоновый воркер раз в минуту (таймауты, автозакрытие, награды сезона).
- **Фронтенд**: PWA без сборки: `wwwroot/index.html` + ES-модули `js/*.js` + `css/app.css`, hash-роутер, `sw.js` (network-first + офлайн).
- **Google Play**: TWA (Bubblewrap/PWABuilder), `/.well-known/assetlinks.json` отдаётся из env, отдельные страницы `privacy.html`, `terms.html`, `delete-account.html`.

## Переменные окружения
Полный список и примеры — в `.env.example`. Обязательные в Production: `JWT_SECRET` (не короче 32 символов, иначе сервер не стартует), `ADMIN_NAMES`, `ANDROID_SHA256`.

## 1. Запуск и деплой бэкенда
```powershell
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT="Development"; dotnet run        # http://localhost:8080
```
- Новая миграция после изменения моделей: `dotnet ef migrations add <Имя> -o Data/Migrations`. На сервере она применится сама при старте.
- Старые `users.json` / `requests.json` импортируются автоматически, если БД пустая (пароли совместимы).
- Docker:
  ```bash
  docker build -t komek .
  docker run -d --name komek -p 8080:8080 -v komek-data:/data --env-file .env --restart unless-stopped komek
  ```
- Нужен HTTPS (TWA без него не работает): Caddy/Nginx перед контейнером или PaaS (Railway, Render, Fly.io; volume монтируется в `/data`).
- Бэкап: ежедневная копия `/data/komek.db` (`sqlite3 komek.db ".backup b.db"`).
- Мониторинг: внешний пинг `GET /health` (UptimeRobot).

## 2. Платежи: перед реальными деньгами
1. Реализуйте `IPaymentProvider` (каркас FreedomPay есть в `Services/Payments.cs`) и задайте `PAYMENT_PROVIDER`. Вебхук: `POST /api/payments/webhook/{provider}`.
2. ⚠️ **Платные заявки (эскроу)**: держать деньги клиентов на своём счёте в РК может требовать статуса платёжного агента. Используйте маркетплейс/сплит-продукт провайдера (например, сплит-платежи FreedomPay или Kaspi для бизнеса) и проверьте схему с юристом.
3. ⚠️ **Продвижение — это цифровая услуга.** По правилам Google Play её покупка внутри Android-приложения должна идти через **Google Play Billing**. Физические услуги (платные заявки) можно оплачивать внешним эквайрингом. Варианты для сборки в Play:
   - (а) в TWA продвигать заявки только за бонусы, а покупку за деньги оставить на сайте;
   - (б) подключить Digital Goods API + Play Billing и проверять `purchaseToken` на сервере (отдельный `IPaymentProvider` «googleplay»).
4. Старый блок с номером личной карты для доната убран: донаты физлицу в приложении нарушают правила Play.

## 3. Упаковка PWA в .aab
1. Задеплойте на HTTPS-домен и проверьте Lighthouse → PWA (manifest, SW, иконки 192/512/maskable).
2. Соберите проект:
   - **PWABuilder** (проще): https://www.pwabuilder.com → URL → Android → Package ID `kz.komek.app` → скачайте `.aab` + `signing.keystore` + `assetlinks.json`;
   - **или Bubblewrap**:
     ```bash
     npm i -g @bubblewrap/cli
     bubblewrap init --manifest https://ВАШ_ДОМЕН/manifest.webmanifest
     bubblewrap build        # app-release-bundle.aab
     ```
3. Возьмите SHA-256 отпечаток. Если включён **Play App Signing**, берите отпечаток из Play Console → Setup → App signing, а не только из локального ключа. Укажите его в env `ANDROID_SHA256` (несколько — через запятую) и `ANDROID_PACKAGE`, затем перезапустите сервер и проверьте `https://ДОМЕН/.well-known/assetlinks.json`.
4. Сохраните keystore и пароль в надёжном месте: без них приложение не обновить.

## 4. Google Play Console
- Аккаунт разработчика ($25). Новым личным аккаунтам нужен **закрытый тест: 12+ тестировщиков в течение 14 дней** до выхода в прод.
- Store listing: иконка 512, feature graphic 1024×500, 4–8 скриншотов (Лента, Заявка, Рейтинг, Квесты, Профиль), описание на ru/kk.
- **Privacy policy URL**: `https://ДОМЕН/privacy.html`.
- **Data deletion URL**: `https://ДОМЕН/delete-account.html` (в приложении: Профиль → Профиль и аккаунт → Удалить).
- **Data safety**: собираются имя пользователя, телефон и адрес (в заявках), сообщения, история покупок, идентификаторы устройства (User-Agent). Передача шифруется, данные можно удалить, рекламы и трекинга нет.
- Content rating: соцвзаимодействие и обмен контактами между пользователями. Target audience: 18+.
- Тестовый аккаунт для ревью (App access): создайте отдельного пользователя.
- Перед продом: заполните `[поля]` в `privacy.html` / `terms.html`, переключите `PAYMENT_PROVIDER` с `mock`.

## 5. Первые шаги локального маркетинга (один город, например Алматы)
1. **Холодный старт одного района**: 20–30 «первых помощников» (студенты, волонтёрские клубы вузов, ОСИ/КСК домов) с заранее выданной галочкой ✓.
2. **Чаты ЖК в WhatsApp и Telegram**: пост «нужна помощь / могу помочь» со ссылкой; админам чатов — ранг «Надёжный» и бонусы.
3. **Офлайн**: QR-листовки в подъездах, аптеках и у магазинов («Сосед поможет донести сумки — бесплатно»).
4. **Сезон 1 с призами**: топ-3 города получают бонусы и публичное упоминание. Короткие видео историй помощи в TikTok и Instagram Reels (ru/kk).
5. **Партнёрства**: акиматы и центры соцобслуживания (помощь пожилым), зоомагазины (выгул), сервисные мастера (платные заявки).
6. **Метрики**: WAU, доля заявок, взятых за 24 часа, удержание D1/D7 (серии), конверсия в продвижение. Смотреть в разделе «Модерация» → статистика.
