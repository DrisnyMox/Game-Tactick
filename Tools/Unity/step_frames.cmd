rem
@echo off
rem Из корня проекта, где бы он ни лежал: редактор CLI находит по текущей папке
setlocal & cd /d "%~dp0..\.."
rem Первая строка пустая: cmd спотыкается о метку UTF-8 в начале файла.
rem Прокручивает Play mode на паузе по одному кадру и пишет строку ProbeFrame.cs на каждый кадр.
rem Запуск из корня проекта: Tools\Unity\step_frames.cmd <число кадров>
set P=--caller plugin --skill unity-cli --format json
unity command script eval %P% -- --code "UnityEditor.EditorApplication.isPaused = true; return 0;" >NUL 2>NUL
for /l %%i in (1,1,%1) do (
    unity command script eval %P% -- --code "UnityEditor.EditorApplication.Step(); return 0;" >NUL 2>NUL
    unity command script run %P% -- --file Tools/Unity/ProbeFrame.cs 2>NUL | findstr /c:"\"result\":\"f="
)
unity command script eval %P% -- --code "UnityEditor.EditorApplication.isPaused = false; return 0;" >NUL 2>NUL
