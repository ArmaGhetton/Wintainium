# Проверяет, какие видимые строки ещё не переведены.
#
#   powershell -ExecutionPolicy Bypass -File tools/audit-localization.ps1
#   powershell -ExecutionPolicy Bypass -File tools/audit-localization.ps1 -FailOnMissing
#
# Строки берутся из XAML-атрибутов (Text/Header/Content/ToolTip/Title) и из литералов C#.
# Строка считается переведённой, если она есть в ru.json как точный ключ или подходит под шаблон.
#
# JSON читается JavaScriptSerializer: ConvertFrom-Json в PowerShell 5.1 падает на ключах,
# которые отличаются только регистром ("Update" и "UPDATE"), а в словаре они разные.

param(
    [switch]$FailOnMissing,
    [int]$ShowFirst = 40
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Web.Extensions

$root = Split-Path -Parent $PSScriptRoot
$appDir = Join-Path $root 'src/Wintainium.App'
$coreDir = Join-Path $root 'src/Wintainium.Core'
$dictPath = Join-Path $appDir 'Localization/ru.json'
$coreDictPath = Join-Path $appDir 'Localization/ru-core.json'

if (-not (Test-Path $dictPath)) { throw "Не найден словарь: $dictPath" }

$serializer = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$serializer.MaxJsonLength = [int]::MaxValue

$exact = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
$templates = @()

foreach ($path in @($dictPath, $coreDictPath)) {
    if (-not (Test-Path $path)) { continue }
    $json = [System.IO.File]::ReadAllText($path, [System.Text.Encoding]::UTF8)
    $dict = $serializer.DeserializeObject($json)

    foreach ($key in $dict['strings'].Keys) { [void]$exact.Add([string]$key) }
    foreach ($t in $dict['templates']) {
        $escaped = [regex]::Escape([string]$t['from'])
        $pattern = '^' + ($escaped -replace '\\\{(\d+)\\\}', '(.*?)') + '$'
        $templates += [regex]::new($pattern, [System.Text.RegularExpressions.RegexOptions]::Singleline)
    }
}

function Normalize-Interpolation([string]$text) {
    # $"...{app.Name}..." -> "...{0}...", so a C# literal can be compared with a dictionary template
    $sb = New-Object System.Text.StringBuilder
    $at = 0
    $i = 0
    foreach ($m in [regex]::Matches($text, '\{[^{}]+\}')) {
        [void]$sb.Append($text.Substring($at, $m.Index - $at))
        [void]$sb.Append('{').Append($i).Append('}')
        $i++
        $at = $m.Index + $m.Length
    }
    [void]$sb.Append($text.Substring($at))
    return $sb.ToString()
}

function Test-Covered([string]$text) {
    if ($exact.Contains($text)) { return $true }
    foreach ($rx in $templates) { if ($rx.IsMatch($text)) { return $true } }
    if ($text.Contains('{')) {
        $normalized = Normalize-Interpolation $text
        if ($exact.Contains($normalized)) { return $true }
        foreach ($rx in $templates) { if ($rx.IsMatch($normalized)) { return $true } }
    }
    return $false
}

function Test-UiText([string]$text) {
    if ([string]::IsNullOrWhiteSpace($text) -or $text.Length -lt 3) { return $false }
    if ($text -match '^[{#$]') { return $false }
    if ($text -match '^[A-Za-z0-9_.\\/:%\{\}\[\]-]+$') { return $false }
    if ($text -match '^https?://|^System\.|^Microsoft\.|^Segoe|^Consolas|^Cascadia|^application/|^text/|^image/|^Mozilla/') { return $false }
    if ($text -match '(?i)Select-Object|Where-Object|-match|Get-|Set-|rmdir|\$env:|regex|\\d\{|\\\\') { return $false }
    if ($text -notmatch '[A-Za-z]{2,}') { return $false }
    if (($text -split '\s+').Count -lt 2 -and $text.Length -lt 12) { return $false }
    return $true
}

$found = [System.Collections.Generic.List[object]]::new()

Get-ChildItem -LiteralPath $appDir, $coreDir -Recurse -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
    ForEach-Object {
        $file = $_
        if ($file.Extension -eq '.xaml') {
            $text = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8)
            foreach ($m in [regex]::Matches($text, '(?<attr>Text|Header|Content|ToolTip|Title)="(?<val>[^"{][^"]*)"')) {
                $value = $m.Groups['val'].Value
                if (Test-UiText $value) {
                    $found.Add([pscustomobject]@{ File = $file.Name; Text = $value })
                }
            }
            return
        }

        if ($file.Extension -ne '.cs') { return }
        $lineNo = 0
        foreach ($line in [System.IO.File]::ReadAllLines($file.FullName, [System.Text.Encoding]::UTF8)) {
            $lineNo++
            if ($line -match '^\s*//') { continue }
            foreach ($m in [regex]::Matches($line, '"((?:[^"\\]|\\.)*)"')) {
                $value = $m.Groups[1].Value
                if (Test-UiText $value) {
                    $found.Add([pscustomobject]@{ File = $file.Name; Line = $lineNo; Text = $value })
                }
            }
        }
    }

$missing = @($found | Where-Object { -not (Test-Covered $_.Text) })
$uniqueMissing = @($missing | Select-Object -ExpandProperty Text | Sort-Object -Unique)

$inCode = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
foreach ($f in $found) { [void]$inCode.Add($f.Text) }

$allSource = New-Object System.Text.StringBuilder
Get-ChildItem -LiteralPath $appDir, $coreDir -Recurse -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' -and ($_.Extension -eq '.cs' -or $_.Extension -eq '.xaml') } |
    ForEach-Object { [void]$allSource.AppendLine([System.IO.File]::ReadAllText($_.FullName, [System.Text.Encoding]::UTF8)) }
$sourceText = $allSource.ToString()

$stale = @($exact | Where-Object { -not $inCode.Contains($_) -and $sourceText.IndexOf($_, [System.StringComparison]::Ordinal) -lt 0 } | Sort-Object)

"Строк в словаре: $($exact.Count); шаблонов: $($templates.Count)"
"Строк интерфейса найдено: $($found.Count)"
"Не переведено вхождений: $($missing.Count), уникальных фраз: $($uniqueMissing.Count)"
"Ключей, которых больше нет в коде (кандидаты на удаление): $($stale.Count)"

if ($uniqueMissing.Count -gt 0) {
    ""
    "=== Не переведено по файлам ==="
    $missing | Group-Object File | Sort-Object Count -Descending |
        ForEach-Object { "{0,4}  {1}" -f $_.Count, $_.Name }

    ""
    "=== Не переведено (первые $ShowFirst) ==="
    $missing | Select-Object -First $ShowFirst |
        ForEach-Object { "{0}:{1}  {2}" -f $_.File, $_.Line, $_.Text }
}

if ($stale.Count -gt 0) {
    ""
    "=== В словаре, но не встречается в коде (первые $ShowFirst) ==="
    $stale | Select-Object -First $ShowFirst | ForEach-Object { "     $_" }
}

if ($FailOnMissing -and $uniqueMissing.Count -gt 0) {
    exit 1
}

exit 0
