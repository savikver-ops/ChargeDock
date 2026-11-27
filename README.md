# ChargeDock

## Русский

ChargeDock — небольшое приложение для Windows 11, которое показывает заряд беспроводных устройств в системном трее.

Поддерживаются:

- Logitech G Pro Wireless через LIGHTSPEED‑приёмник и USB‑подключение;
- Logitech G435 через LIGHTSPEED‑приёмник `046D:0ADF`.

Возможности:

- отдельные иконки мыши и наушников в трее;
- всплывающая карточка с зарядом, статусом зарядки и прогнозом времени работы;
- сглаживание скачков показаний;
- сохранение истории заряда в `data/charge-history.csv`;
- прогноз расхода по накопленной статистике;
- запуск вместе с Windows;
- настройки интервала обновления и видимости иконок;
- минималистичный интерфейс в тёмной теме.

Приложение работает локально и не использует сеть для чтения заряда.

## English

ChargeDock is a lightweight Windows 11 application that displays wireless device battery levels in the system tray.

Supported devices:

- Logitech G Pro Wireless through its LIGHTSPEED receiver and USB connection;
- Logitech G435 through the LIGHTSPEED receiver `046D:0ADF`.

Features:

- separate mouse and headset tray icons;
- a compact popup card with battery level, charging status and estimated remaining time;
- smoothing for unstable battery readings;
- persistent battery history in `data/charge-history.csv`;
- discharge-rate and remaining-time estimates;
- Windows startup support;
- settings for polling interval and tray icon visibility;
- a minimal dark user interface.

The application works locally and does not use network access to read battery data.

## Project layout

- `source/` — C# WPF source code;
- `assets/` — application and device icons;
- `data/` — local battery history;
- `HeadsetMouseBattery.exe` — published Windows build.

## License

Private project. Add a license before public redistribution.
