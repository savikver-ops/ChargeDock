$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root "source\HeadsetMouseBattery.csproj"
$publish = Join-Path $root "publish"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "Не найден .NET SDK 10. Установите его с https://dotnet.microsoft.com/download/dotnet/10.0"
    Read-Host "Нажмите Enter для выхода"
    exit 1
}

dotnet publish $project -c Release -r win-x64 --self-contained false -o $publish

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$exe = Join-Path $publish "HeadsetMouseBattery.exe"
$desktop = [Environment]::GetFolderPath("Desktop")
$shortcutPath = Join-Path $desktop "ChargeDock.lnk"
$shell = New-Object -ComObject WScript.Shell
$shortcut = $shell.CreateShortcut($shortcutPath)
$shortcut.TargetPath = $exe
$shortcut.WorkingDirectory = $publish
$shortcut.IconLocation = "$exe,0"
$shortcut.Save()

Start-Process -FilePath $exe -WorkingDirectory $publish -WindowStyle Hidden
Write-Host "ChargeDock установлен в папку publish. Ярлык создан на рабочем столе."
Read-Host "Нажмите Enter для выхода"
