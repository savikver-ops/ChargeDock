# Установка и использование / Installation and use

Русская инструкция в обычном текстовом формате доступна в [INSTALL.txt](../INSTALL.txt).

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
