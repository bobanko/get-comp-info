# Comp Info Cloud

Облачная часть: Cloudflare Worker с API для программы и веба, база D1, вход в веб через Cloudflare Access. Требования описаны в [../CLOUD.md](../CLOUD.md).

```text
src/
  index.ts          маршрутизация, ошибки, раздача ./public
  auth.ts           личные ключи (программа) и токены Cloudflare Access (веб)
  devices.ts        записи устройств: ревизии, история, конфликты, мягкое удаление
  routes/console.ts /api/client — синхронизация программы
  routes/web.ts     /api/web — устройства, ключи, пользователи
migrations/         схема D1
public/             веб-интерфейс (пока заглушка)
test/               тесты в среде Workers (Miniflare)
```

## Разработка

Нужны Node.js 22+ и pnpm (`npm install -g pnpm@12.21.0`; версия записана в `packageManager` в `package.json`).
Скрипты установки пакетов разрешены только esbuild и workerd, новые версии ставятся не раньше чем через 7 дней
после выхода (`pnpm-workspace.yaml`).

```powershell
pnpm install
pnpm test                  # тесты
pnpm run typecheck         # проверка типов
pnpm run types             # пересоздать worker-configuration.d.ts после правки wrangler.jsonc
```

Локальный запуск:

```powershell
Copy-Item .dev.vars.example .dev.vars
pnpm run db:migrate:local
pnpm exec wrangler d1 execute comp-info --local --command "INSERT INTO users (email, name, role, active, created_at) VALUES ('admin@example.com', 'Dev admin', 'admin', 1, '2026-01-01T00:00:00Z')"
pnpm run dev
```

Откройте http://localhost:8787. Запросы на `localhost` выполняются от имени `DEV_AUTH_EMAIL` из `.dev.vars`, без Cloudflare Access; на настоящем домене эта переменная не действует. Скрипт `dev` передаёт Worker'у адрес `localhost`, иначе wrangler подставил бы боевой домен из `routes`.

Если при автоматической перезагрузке wrangler падает с `SQLITE_BUSY`, остановите его и запустите заново; проверьте, что не остались процессы `workerd` от прошлых запусков.

Веб-интерфейс лежит в `public/`: обычные ES-модули без сборки (`js/app.js` — маршруты, `js/pages/*` — страницы, `js/logic.js` — логика без DOM, она покрыта тестами `test/web-logic.test.ts`).

## Развёртывание

1. Войти в Cloudflare: `pnpm exec wrangler login`.
2. Создать базу: `pnpm exec wrangler d1 create comp-info`. Полученный `database_id` вписать в `wrangler.jsonc`.
3. Применить схему: `pnpm run db:migrate:remote`.
4. Опубликовать Worker: `pnpm run deploy`. Он работает только на своём домене из `routes` (сейчас `comp-info.chagear.top`, домен должен быть подключён к аккаунту Cloudflare). Адреса workers.dev выключены, чтобы Access нельзя было обойти.
5. Настроить Cloudflare Access. Сейчас настроено так (команда `chagear.cloudflareaccess.com`):
   - метод входа **One-time PIN** (код на почту);
   - переиспользуемая политика **Comp Info team**: Allow, Include → **Everyone**. Код входа получает любая почта; кого пускать, решает Worker по таблице `users`, а новые люди оставляют запрос на доступ, который подтверждает администратор;
   - приложение **Comp Info** (self-hosted) для `comp-info.chagear.top` с этой политикой. У адреса есть исключения (overrides) `/api/client/*` и `/api/release` с поведением `public`: программа и GitHub Actions ходят туда без входа через браузер, а защищают эти пути личные ключи и OIDC-токен GitHub Actions (секретов для публикации версий не нужно);
   - **Application Audience (AUD) Tag** приложения и домен команды вписаны в `wrangler.jsonc`.
6. После изменения `ACCESS_TEAM_DOMAIN` или `ACCESS_AUD` в `wrangler.jsonc` снова выполнить `pnpm run deploy`.
7. Создать первого администратора:

   ```powershell
   pnpm exec wrangler d1 execute comp-info --remote --command "INSERT INTO users (email, name, role, active, created_at) VALUES ('you@company.com', 'Имя', 'admin', 1, '2026-10-23T00:00:00Z')"
   ```

   Остальных пользователей добавляет администратор на странице «Пользователи» веб-интерфейса.

Тот, кого нет в таблице `users`, после входа через Access видит «Запрос отправлен», а администратор пускает или отклоняет его на странице «Пользователи». Отключённые пользователи получают 403.
