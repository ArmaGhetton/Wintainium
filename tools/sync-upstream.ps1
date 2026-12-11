# Подтягивает новую версию автора в форк и сразу проверяет словарь перевода.
#
#   pwsh -File tools/sync-upstream.ps1
#
# Что делает:
#   1. git fetch upstream (репозиторий автора) + теги;
#   2. переключается на ветку перевода (по умолчанию ru) и вливает upstream/main;
#   3. запускает аудит: какие новые/изменённые строки остались без перевода.
#
# Конфликт возможен только в точках интеграции (см. LOCALIZATION.md): их обычно 3-4 файла.
# После разрешения конфликта запустите скрипт ещё раз.

param(
    [string]$Branch = 'ru',
    [string]$Remote = 'upstream',
    [string]$UpstreamBranch = 'main',
    [switch]$Rebase
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if ((git remote) -notcontains $Remote) {
        throw "Нет remote '$Remote'. Добавьте: git remote add $Remote https://github.com/Ay1man2/Wintainium.git"
    }

    git fetch $Remote --tags
    git checkout $Branch

    $target = "$Remote/$UpstreamBranch"
    if ($Rebase) {
        git rebase $target
    } else {
        git merge --no-edit $target
    }

    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "Вливание не прошло: разрешите конфликты в точках интеграции и повторите." -ForegroundColor Yellow
        Write-Host "Файлы, которые правил перевод, перечислены в LOCALIZATION.md (раздел 'Точки интеграции')."
        exit 1
    }

    Write-Host ""
    Write-Host "Проверка покрытия перевода:" -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot 'audit-localization.ps1')
} finally {
    Pop-Location
}
