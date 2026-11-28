# ChargeDock

## Русский

ChargeDock — приложение для Windows 11, которое показывает заряд Logitech G435 и Logitech G PRO X SUPERLIGHT в системном трее.

Возможности:

- отдельные иконки мыши и наушников в трее;
- обновление заряда каждую секунду;
- всплывающие карточки с зарядом и прогнозом времени работы;
- сглаживание скачков показаний;
- история заряда в `data/charge-history.csv`;
- исключение пауз, когда компьютер был выключен;
- включение и отключение автозапуска из настроек;
- запуск вместе с Windows в скрытом режиме, только с иконками в трее;
- минималистичный тёмный интерфейс.

Поддерживаемые устройства:

- Logitech G435 через LIGHTSPEED-приёмник `046D:0ADF`;
- Logitech G PRO X SUPERLIGHT через LIGHTSPEED-приёмник и USB.

Приложение работает локально и не использует сеть для чтения заряда.

## English

ChargeDock is a Windows 11 application that displays battery levels for Logitech G435 and Logitech G PRO X SUPERLIGHT in the system tray.

Features:

- separate mouse and headset tray icons;
- battery polling every second;
- popup cards with battery level and estimated remaining time;
- smoothing for unstable readings;
- persistent history in `data/charge-history.csv`;
- inactive periods while the computer is off are excluded;
- startup can be enabled or disabled in settings;
- Windows startup runs silently with tray icons only;
- minimal dark interface.

Supported devices:

- Logitech G435 through LIGHTSPEED receiver `046D:0ADF`;
- Logitech G PRO X SUPERLIGHT through its LIGHTSPEED receiver and USB.

The application works locally and does not use network access to read battery data.

## Project layout

- `source/` — C# WPF source code;
- `assets/` — application and device icons;
- `data/` — local battery history;
- `HeadsetMouseBattery.exe` — published Windows build.

## License

Private project. Add a license before public redistribution.
