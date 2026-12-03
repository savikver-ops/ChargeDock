# Установка и использование / Installation and use

Русская инструкция в обычном текстовом формате доступна в [INSTALL.txt](../INSTALL.txt).

## Готовая сборка / Ready-to-run build

[Скачайте ChargeDock 1.0.79 для Windows 11 x64](https://github.com/savikver-ops/ChargeDock/raw/refs/heads/main/downloads/ChargeDock-1.0.79-Windows-x64.zip), распакуйте архив целиком и запустите `HeadsetMouseBattery.exe`. Среда .NET уже включена. При первом запуске в новой папке история начнёт собираться с нуля.

[Download ChargeDock 1.0.79 for Windows 11 x64](https://github.com/savikver-ops/ChargeDock/raw/refs/heads/main/downloads/ChargeDock-1.0.79-Windows-x64.zip), extract the whole archive and run `HeadsetMouseBattery.exe`. The .NET runtime is included. A fresh folder starts with an empty history.

### Обновление / Updating

Выйдите из ChargeDock через меню значка в трее, затем распакуйте новый архив в папку со старым EXE. Чтобы сохранить историю и журналы, оставьте папку `data` рядом с EXE.

Exit ChargeDock from its tray menu, then extract the new archive into the folder containing the old EXE. Keep the `data` folder next to the executable to preserve history and logs.

### Журналы / Logs

В настройках нажмите **«Открыть папку с логами»**. Проводник откроет `data\telemetry`, где можно выбрать `App.log`, `G435.log` и `Mouse.log` для отправки вручную.

In Settings, choose **«Открыть папку с логами»** (Open logs folder). File Explorer opens `data\telemetry`, where you can select the files to share manually.


## Сборка вручную / Manual build

На Windows 11 x64 установите .NET SDK 10 и выполните команду в корне распакованного проекта.

On Windows 11 x64, install the .NET 10 SDK and run this command from the extracted project directory.

```powershell
dotnet publish .\source\HeadsetMouseBattery.csproj -c Release -r win-x64 --self-contained false -o .\publish
```

Запустите `publish\HeadsetMouseBattery.exe`. Чтобы одновременно создать ярлык, используйте `Install-ChargeDock.bat`.

Run `publish\HeadsetMouseBattery.exe`. To build and create a desktop shortcut in one step, run `Install-ChargeDock.bat`.

## Tray and troubleshooting

Check the Windows tray overflow if the tray icons are hidden. Hover over either icon for its battery card. The window close button hides the main window. To restart the background process, right-click either device icon and select «Критический перезапуск значков».

If readings are missing, check that the receiver is plugged in and the device is powered on. The G435 percentage is estimated from voltage. The time range may be unavailable until there are enough reliable discharge readings.

To uninstall, turn off startup in Settings, choose «Выход» in the tray menu and remove the extracted application folder. Back up the `data` folder next to the executable if you want to keep history and logs.
