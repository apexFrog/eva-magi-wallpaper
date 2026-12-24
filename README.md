<div align="center">

# EvaMagiWallpaper

**Живые обои рабочего стола для Windows 10 и Windows 11 в стиле NERV MAGI с живым мониторингом лимитов нейросетей**

Консилиум **MAGI** (GPT / Codex, Claude, Gemini / Antigravity) прямо на рабочем столе: живые квоты и таймеры сброса, всплывающие HUD-виджеты в духе *Neon Genesis Evangelion* и [Evangelion UI](https://www.ff.bio/ui/evangelion), интеграция с медиаплеером Windows (SMTC) и полноценное окно настроек — без стороннего софта вроде Wallpaper Engine.

[![Latest Release](https://img.shields.io/github/v/release/apexFrog/eva-magi-wallpaper?label=Release&style=for-the-badge&color=111114)](https://github.com/apexFrog/eva-magi-wallpaper/releases/latest)
[![Download ZIP](https://img.shields.io/badge/Download-ZIP%20Archive-2ea44f?style=for-the-badge&logo=windows)](https://github.com/apexFrog/eva-magi-wallpaper/releases/latest/download/EvaMagiWallpaper-win-x64.zip)
[![.NET 8](https://img.shields.io/badge/.NET-8.0%20WinForms%20%2B%20WebView2-512BD4?style=for-the-badge&logo=dotnet)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D6?style=for-the-badge&logo=windows11)](#требования)

<br>

<img src="assets/preview.png" alt="EvaMagiWallpaper — MAGI Neural Quota Console" width="100%" />

---

### Быстрая загрузка

👉 **[Последний релиз (Latest Release)](https://github.com/apexFrog/eva-magi-wallpaper/releases/latest)**  
📦 **[Скачать готовый ZIP-архив (`EvaMagiWallpaper-win-x64.zip`)](https://github.com/apexFrog/eva-magi-wallpaper/releases/latest/download/EvaMagiWallpaper-win-x64.zip)**

</div>

---

## Возможности

- **Настоящие живые обои (`WorkerW`)** — встраиваются прямо под иконки рабочего стола Windows 10 и Windows 11. При выходе или аварийном завершении тихий сторож (`--watch-pid`) автоматически скрывает `WorkerW` и мгновенно возвращает ваши родные обои без чёрного экрана.
- **Широкоформатная консоль MAGI** — три крупных блока (**GPT-5.4**, **Claude Opus 5.5**, **Gemini 4 Neon**) с точным уровнем остатка квоты, цветовой индикацией (`голубой` — норма, `янтарный` — мало, `красный` — лимит исчерпан), штампом решения (`承認 / 審議中 / 否決`) и гибким масштабированием (`55%–100%` + готовые пресеты).
- **Интерактивная проверка MAGI и анимация пополнения до 100%** — клик прямо по кнопке **`MAGI`** в центре рабочего стола запускает каноническую анимацию голосования (`審議中` + поочерёдный опрос трёх блоков + перебор кодов) и подтягивает свежие лимиты; при пополнении квоты до `100%` проигрывается плавная анимация зарядки со световым лучом и штампом `充填完了 // 100% RESTORED`.
- **Атмосфера Evangelion** — две темы (`NERV Original` и `Modern Minimal`), верхняя и нижняя полосы предупреждения с автоопределением высоты панели задач, вертикальные бегущие колонки японских иероглифов по краям экрана, опциональные активные соты EVA и CRT-сканлайны.
- **8 периодических всплывающих HUD-окон** (умный алгоритм размещения избегает перекрытия текста с лимитами и меняет места появления по всему экрану):
  - **ACTIVE TIME REMAINING** — 7-сегментный таймер до конца текущего трека (Windows SMTC: Spotify, браузеры, Яндекс Музыка и др.) или до ближайшего сброса квоты.
  - **NOW PLAYING** — карточка текущего трека в стиле NERV (автоматически всплывает при смене песни).
  - **Level Bars** (`ff.bio`) — столбиковое сравнение остатков квот по всем узлам.
  - **Phase Harmonics** (`ff.bio`) — живой двухлучевой осциллограф синхронизации.
  - **A.T. Field Radar** (`ff.bio`) — вращающийся радар нейтрализации A.T.-поля.
  - **Offset Strips** (`ff.bio`) — горизонтальные полосы статуса `LOCK / DRIFT / LIMIT`.
  - **Tactical Quota** (`ff.bio`) — компактная таблица `NODE | 5H | WK | ST`.
  - **NERV Alert** — японские тревожные баннеры (`PATTERN BLUE`, `SYNC RATIO 400%` и др.).
- **Гибкий выбор источников лимитов** ([`scripts/update_limits.py`](scripts/update_limits.py)) — работает на стандартной библиотеке Python без установки зависимостей:
  - **Antigravity CLI** (`agy -p "/usage" --output-format json`) — живые 5-часовые и недельные квоты Gemini и Claude/GPT.
  - **Codex CLI** — автоматическое чтение `rate_limits` из `~/.codex/sessions/`.
  - **Приложение Claude / Claude Code** — локальные логи `~/.claude/projects/` и кэш приложения.
  - **Ручной режим** — задание процентов и таймеров через окно настроек или CLI (`python scripts/update_limits.py --set claude 72 --reset 3h20m`).
- **Полноценное окно настроек в трее** — двойной клик по иконке в системном трее открывает NERV-настройки с 3 вкладками (*Внешний вид*, *Всплывающие окна*, *Узлы MAGI и лимиты*), пресетами масштаба, кнопками мгновенного теста каждого виджета, режимом окна и автозапуском с Windows.

---

## Быстрый старт

1. Скачайте и распакуйте `EvaMagiWallpaper-win-x64.zip` из [Releases](https://github.com/apexFrog/eva-magi-wallpaper/releases/latest).
2. Запустите `Start-MAGI-Wallpaper.bat` (или `EvaMagiWallpaper.exe`).
3. Двойной клик по иконке в трее откроет **Настройки**.

### Полезные аргументы запуска

```powershell
# Обычный запуск как живые обои рабочего стола
.\Start-MAGI-Wallpaper.bat

# Запуск в обычном окне (предпросмотр)
.\Start-MAGI-Wallpaper.bat --preview

# Принудительно восстановить стандартные обои Windows
.\EvaMagiWallpaper.exe --restore-desktop
```

---

## Сборка из исходников

```powershell
dotnet build app\EvaMagiWallpaper.csproj -c Release
python scripts\update_limits.py
.\Start-MAGI-Wallpaper.bat
```

---

## Требования

- **Windows 10** (19041+) или **Windows 11**
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Microsoft Edge WebView2 Runtime** (предустановлен в Windows 10/11)
- **Python 3.10+** (для `scripts/update_limits.py`; сторонние пакеты не требуются)

---

## Лицензия

[MIT](LICENSE)
