# ChargeDock 1.0.79

ChargeDock показывает заряд **Logitech G435** и **Logitech G PRO X SUPERLIGHT** в системном трее Windows 11.

![Главное окно ChargeDock 1.0.79](docs/main-window.jpg)

## Скачать для Windows 11

**[Скачать готовый ChargeDock 1.0.79 для Windows x64](https://github.com/savikver-ops/ChargeDock/raw/refs/heads/main/downloads/ChargeDock-1.0.79-Windows-x64.zip)**

Распакуйте ZIP целиком и запустите `HeadsetMouseBattery.exe`. .NET включён в сборку. При первом запуске в новой папке история начнёт собираться с нуля. Для обновления выйдите из ChargeDock через меню трея и распакуйте архив поверх файлов в папке, где лежит старый EXE. Сохраните папку `data`, чтобы перенести историю и настройки, которые хранятся в ней.

## Тестовая сборка 1.0.80 для G435 с приёмником 0ACB

**[Скачать тестовую сборку для Windows 11 x64](https://github.com/savikver-ops/ChargeDock/raw/refs/heads/main/downloads/ChargeDock-1.0.80-Test-Windows-x64.zip)**

Выйдите из старой версии через меню трея, распакуйте архив в отдельную папку и запустите `HeadsetMouseBattery.exe`. Тестовая версия сама определяет USB-приёмник G435. На `046D:0ADF` заряд читается автоматически. На `046D:0ACB` откройте настройки и нажмите **«Проверить заряд G435 (0ACB)»**. Проверка может кратковременно прервать звук и работу микрофона. После неё появится примерный процент и время ручного замера. Проверка на реальном `0ACB` ещё нужна.

## Возможности

- Два значка устройств в трее с независимыми переключателями видимости.
- Карточка при наведении показывает заряд, состояние зарядки и примерный диапазон оставшегося времени. В настройках можно выбрать один из четырёх вариантов шкалы и посмотреть его пример.
- Ярлык открывает главное окно. Крестик скрывает окно, а мониторинг продолжается в трее. Автозапуск Windows работает в фоне.
- В меню значка доступны полный перезапуск ChargeDock и выход.
- В настройках есть статистика для каждого устройства, отдельный сброс с подтверждением и ручная очистка истории старше 30 дней.

![Настройки ChargeDock 1.0.79 с кнопкой открытия логов](docs/settings-window.jpg)

## Сборка из исходников

1. Скачайте текущие исходники тестовой версии 1.0.80 через **Code → Download ZIP** и распакуйте в постоянную папку.
2. Установите [.NET SDK 10 для Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0).
3. Запустите **Install-ChargeDock.bat**. Он соберёт приложение в папку `publish`, создаст ярлык на рабочем столе и откроет окно.

Подробные шаги и устранение неполадок есть в [инструкции](docs/INSTALL.md) и в текстовом файле [INSTALL.txt](INSTALL.txt).

## Что изменилось в 1.0.79

Кнопка **«Открыть папку с логами»** в настройках открывает Проводник. Файлы App.log, G435.log и Mouse.log можно выбрать и отправить вручную.

## Как работает прогноз

G435 через приёмник LIGHTSPEED `046D:0ADF` сообщает напряжение, из которого ChargeDock оценивает процент. Для прогноза приоритет имеют подходящие измерения за последние 90 минут. При нехватке свежих данных используются участки до 12 часов. Для мыши используется до 72 часов наблюдений. Длительные паузы исключаются. Опрос планируется раз в секунду, а новые показания появляются после ответа устройства.

История и подробные журналы остаются локально в папке `data` рядом с приложением. Автоматического удаления нет.

## English

The 1.0.80 test build detects both G435 receivers. The 0ADF receiver is read automatically. The 0ACB receiver uses a manual check in Settings because reading may briefly interrupt audio and the microphone. Hardware verification on 0ACB is pending.

ChargeDock monitors **Logitech G435** (LIGHTSPEED receiver `046D:0ADF`) and **Logitech G PRO X SUPERLIGHT** on Windows 11. Hover over either tray icon for battery level, charging status and an estimated time range. Settings provide separate tray controls, background startup, four scale previews and per-device history management.

In 1.0.79, the **Open logs folder** button in Settings opens File Explorer so you can share logs manually. The forecast prioritizes the last 90 minutes of suitable G435 readings and falls back to up to 12 hours. The mouse estimate uses up to 72 hours of observations. Long gaps are excluded, and history stays local.

For the ready-to-run Windows x64 build, use the download link above. For a source build, download and extract the source ZIP, install the .NET 10 SDK for Windows x64, then run **Install-ChargeDock.bat**. See the [installation and troubleshooting guide](docs/INSTALL.md).

## Лицензия

Проект предназначен для личного использования.
