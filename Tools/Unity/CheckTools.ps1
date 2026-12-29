# Сухая компиляция скриптов Tools/Unity в открытом Unity Editor: script run --dry-run компилирует скрипт в памяти
# и ничего не запускает. Печатает только скрипты с ошибками и сами ошибки. Код выхода 1 - есть ошибки.
# Нужна после переименований в коде игры: эти скрипты компилируются отдельно и сборка проекта их ошибок не показывает.
# Ссылки по имени через рефлексию (GetField("имя")) так не проверить - их искать поиском по Tools/Unity.
# Запуск из корня проекта: powershell -NoProfile -File Tools\Unity\CheckTools.ps1 [Tools/Unity/ProbeLoop.cs ...]
# Без аргументов - все скрипты папки (около 5 минут).
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$files)
[Console]::OutputEncoding = [Text.Encoding]::UTF8
if (-not $files) { $files = Get-ChildItem Tools\Unity\*.cs | ForEach-Object { "Tools/Unity/" + $_.Name } }

$failed = 0
foreach ($file in $files) {
    # Без --result-only: с ним при ошибке компиляции вместо диагностики приходит "Unknown error".
    # JSON с диагностикой идёт в stdout, текст отказа - в stderr
    $output = unity command script run --file $file --dry-run true --format json 2>&1
    $code = $LASTEXITCODE
    $text = ($output | Where-Object { $_ -isnot [Management.Automation.ErrorRecord] } | Out-String).Trim()
    $result = $null
    try { $result = $text | ConvertFrom-Json } catch { }
    if ($code -eq 0 -and $result) { continue }
    $failed++
    "НЕ КОМПИЛИРУЕТСЯ: $file"
    if (-not $result) { $output | ForEach-Object { "  $_" }; continue }
    foreach ($d in $result.diagnostics) {
        if ($d.severity -eq "error") { "  строка $($d.line + 1): $($d.id) $($d.message)" }
    }
}
if ($failed -eq 0) { "Все скрипты компилируются: $($files.Count)" } else { "С ошибками: $failed из $($files.Count)" }
exit [int]($failed -gt 0)
