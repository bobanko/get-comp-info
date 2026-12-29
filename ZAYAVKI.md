# Версии «Заявок»

«Заявки» — отдельная закрытая программа в своём репозитории. Облако только раздаёт её версии (`cloud/src/zayavki.ts`).

| Запрос | Доступ |
|---|---|
| `POST /api/client/zayavki/release` | GitHub Actions репозитория программы по тегу `v<версия>` (OIDC, как `/api/release`); архив — `Zayavki.exe` и `manifest.json` |
| `GET /api/client/zayavki/latest` | ключ «Заявок»; плоский JSON: `version`, `sha256` и `size` самого exe, `publishedAt`, `notes` (строки через `\n`) |
| `GET /api/client/zayavki/{version}/exe` | ключ «Заявок» |

- Имя репозитория — секрет Worker `ZAYAVKI_REPOSITORY` (`wrangler secret put ZAYAVKI_REPOSITORY`). Не задан — публиковать не может никто.
- Ключ «Заявок» (`api_keys.scope = 'zayavki'`) создаёт администратор на странице «Ключи». Он открывает только эти два запроса,
  на остальные `/api/client/*` отвечает 403 `key_scope`. Обычные ключи (`full`) «Заявки» не открывают. Ключ перестаёт работать,
  если его создатель отключён или больше не администратор.
- Путь лежит под `/api/client/*`, потому что этот путь уже открыт в Cloudflare Access.
- Версии хранятся в `zayavki_releases` (миграция 0010), видны на странице «Версии программ» и в журнале.

Развёртывание: сначала `pnpm run db:migrate:remote`, затем `pnpm run deploy`, затем секрет.
