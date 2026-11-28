CHARGEDOCK

ChargeDock показывает заряд Logitech G435 и Logitech G PRO X SUPERLIGHT в системном трее Windows 11.

БЫСТРЫЙ ЗАПУСК

1. Скачайте репозиторий через Code -> Download ZIP.
2. Распакуйте ZIP полностью в отдельную папку.
3. Установите .NET SDK 10 для Windows.
4. Откройте PowerShell в папке проекта.
5. Выполните:

dotnet publish .\source\HeadsetMouseBattery.csproj -c Release -r win-x64 --self-contained false -o .\publish

6. Запустите:

publish\HeadsetMouseBattery.exe

ПРИМЕЧАНИЕ

В архиве GitHub находится исходный код проекта. Готовый EXE создаётся командой выше.

ВОЗМОЖНОСТИ

- обновление заряда каждую секунду;
- иконки мыши и наушников в системном трее;
- прогноз оставшегося времени работы;
- история заряда;
- автозапуск только иконок трея;
- настройки видимости устройств.

ПОДДЕРЖИВАЕМЫЕ УСТРОЙСТВА

- Logitech G435;
- Logitech G PRO X SUPERLIGHT.

Подробная инструкция находится в файле INSTALL.txt и в папке docs.
