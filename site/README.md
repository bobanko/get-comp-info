# chagear.top

Сайт программ Chagear (до 10.12.2026 — отдельная папка `chagear-site` рядом с репозиторием, теперь `site\` в get-comp-info).

Главная — тёмная страница с карточками HashPot, Chagear Тулбокс, SUSpector, youSBee, FlashStashBee, SupraWeed, Заявки (только для внутреннего использования) и Офіс-трекер (разработка приостановлена). У программ, которые можно скачать, две кнопки: скачать сразу и «Детальніше»; у Тулбокса и SupraWeed — «Незабаром» и «Детальніше». Части названий подсвечены цветом своей программы. Заявки (проект `zayavki-ngu`, «НГУ» в названии на сайте не пишем) и Офіс-трекер (`office-tracker`) — заглушки с неактивной кнопкой.

Лендинги `/hashpot/`, `/toolbox/`, `/suspector/`, `/yousbee/`, `/flashstashbee/`, `/supraweed/` — в той же тёмной теме, что и главная: общий стиль `public/landing.css`, сверху название сайта и «Усі програми» (обе ссылки ведут на главную). Цвет программы — `data-accent` у `<html>`: `green` HashPot, `steel` Тулбокс, `purple` SUSpector, `honey` youSBee, `violet` FlashStashBee, `teal` SupraWeed — те же цвета, что у названий на главной; свечение вверху страницы — тёмный оттенок этого цвета. Значки разделов — `public/img/icons/*.png` (белые маски из шрифта значков Тулбокса, красятся в цвет акцента).

- `src/index.html` и `src/<программа>/index.html` — исходники страниц с метками `{{SUPRAWEED_VERSION}}`, `{{HASHPOT_VERSION}}`, `{{HASHPOT_SIZE}}`, `{{TOOLBOX_VERSION}}`, `{{SUSPECTOR_VERSION}}`, `{{YOUSBEE_VERSION}}`, `{{YOUSBEE_SIZE}}`, `{{FLASHSTASHBEE_VERSION}}`, `{{FLASHSTASHBEE_SIZE}}`, `{{YEAR}}`.
- `build.js` подставляет их и пишет страницы в `public/` (готовые страницы не в git):
  - SupraWeed и HashPot — версия из `..\..\SupraWeed\obj\Version.cs` (его пишет `build.bat` SupraWeed, версия у них общая); `..\..\SupraWeed\bin\HashPot.exe` копируется в `public/download/` (не в git), его размер — на кнопке; нет exe — сборка останавливается: сначала `build.bat` в SupraWeed;
  - Тулбокс — `$script:toolboxVersion` из `console\console-ui.ps1`, SUSpector, youSBee и FlashStashBee — `app\*.version` этого репозитория;
  - youSBee и FlashStashBee скачиваются из GitHub Release `yousbee-v<версия>` / `flashstashbee-v<версия>` (его публикует GitHub Actions по тегу; нет такого выпуска — сборка останавливается), так что сайт раздаёт только собранное на GitHub.
- SUSpector здесь не лежит: кнопка его страницы скачивает `/download/SUSpector.exe`, а версию страница берёт в браузере из `/api/suspector/latest`. Картинки страницы — `public/suspector/`, иконка — `app\suspector.png`.
- `public/` — то, что публикуется; `public/404.html` — страница «Сторінку не знайдено» с кнопкой «На головну».
- Хостинг — Cloudflare Workers, домен `chagear.top`, Worker `chagear-site` (имя в `wrangler.jsonc` не менять: это имя развёрнутого Worker). Статика из `public/`; `worker.js` запускается первым на каждый запрос (`run_worker_first: true`):
  - `/download/SUSpector.exe` и `/api/suspector/*` уходят в Worker Comp Info (`cloud\`) через service binding `COMP_INFO`; поддомен comp-info.chagear.top — только для веб-интерфейса Comp Info;
  - пути сайта — строчными, а Cloudflare сравнивает их с учётом регистра: адрес с заглавными (`/FlashStashBee/`, так ссылалась «О программе» FlashStashBee до 2026.12.10.1 включительно), у которого есть строчный вариант, получает 301 на него;
  - всё остальное, чего нет в `public/`, — `public/404.html` с кодом 404 (`not_found_handling: "404-page"`).

Команды в `site\` (нужен pnpm: `npm install -g pnpm@12.21.0`; скрипты установки разрешены только esbuild и workerd, новые версии
пакетов ставятся не раньше чем через 7 дней после выхода — `pnpm-workspace.yaml`):

- `pnpm run build` — только собрать страницы;
- `pnpm run dev` — собрать и посмотреть локально;
- `pnpm run deploy` — собрать и опубликовать (версии берутся на момент публикации, поэтому после выпуска новой версии программы нужно опубликовать сайт заново).

Иконки Заявок (📮) и Офіс-трекера (🎰) — 3D-эмодзи Microsoft Fluent Emoji (MIT), 256 px. Иконка HashPot — 256-пиксельный PNG из `SupraWeed/app/hashpot.ico`. Иконка тулбокса — `app\icon-source.png` с вырезанным белым фоном, 256 px.
