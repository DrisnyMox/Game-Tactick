# Проверка компиляции проекта в открытом Unity Editor через Unity CLI: обновляет ассеты (новые .cs получают .meta),
# перекомпилирует, ждёт конца и печатает ошибки компиляции. Код выхода 1 - есть ошибки.
# Скрипты Tools/Unity этим не проверяются: для них CheckTools.ps1.
# Запуск из корня проекта: powershell -NoProfile -File Tools\Unity\CheckCompile.ps1
[Console]::OutputEncoding = [Text.Encoding]::UTF8

# Результат команды Unity CLI как объект. Часть команд отдаёт JSON внутри строки JSON.
# Отказ самого CLI (нет редактора, команду переименовали) приходит с success = false
function Read-UnityResult {
    $text = (unity command @args --result-only 2>$null | Out-String).Trim()
    if (-not $text) { return $null }
    $value = $text | ConvertFrom-Json
    if ($value -is [string] -and $value.StartsWith("{")) { $value = $value | ConvertFrom-Json }
    return $value
}

# То же для команд, без которых проверка не имеет смысла: при отказе сразу выйти, а не ждать чужой статус
function Invoke-UnityStep {
    $value = Read-UnityResult @args
    # После неудачной сборки script recompile отвечает отказом "Scripts still have compile errors":
    # это не сбой, сами ошибки ниже отдаст recompile_status
    if ("$args" -eq "script recompile" -and $value.errors.code -eq "COMMAND_FAILED") { return }
    if ($null -eq $value -or $value.success -eq $false) {
        "Команда Unity CLI не выполнена: $args"
        foreach ($item in $value.errors) { "  $($item.message)" }
        exit 1
    }
}

Invoke-UnityStep console clear
Invoke-UnityStep script eval --code "UnityEditor.AssetDatabase.Refresh(); return 1;"
# Refresh сам запускает компиляцию изменённых скриптов: дать ей начаться, прежде чем просить ещё одну
Start-Sleep -Seconds 3
Invoke-UnityStep script recompile

$deadline = (Get-Date).AddMinutes(3)
do {
    Start-Sleep -Seconds 2
    $status = Read-UnityResult script recompile_status
} while ($status.status -notin @("completed", "up_to_date", "idle") -and (Get-Date) -lt $deadline)

if ($status.status -notin @("completed", "up_to_date", "idle")) {
    "Компиляция не закончилась за 3 минуты: $($status.status)"
    exit 1
}
if (-not $status.compilationFailed) {
    "Компиляция без ошибок"
    exit 0
}
"ОШИБКИ КОМПИЛЯЦИИ:"
if ($status.errors.Count -gt 0) {
    foreach ($item in $status.errors) { if ($item -is [string]) { $item } else { $item | ConvertTo-Json -Compress -Depth 4 } }
} else {
    # Список ошибок пуст: взять их из консоли Editor
    $console = Read-UnityResult console get --level error
    foreach ($entry in $console.entries) { $entry.message }
}
exit 1
