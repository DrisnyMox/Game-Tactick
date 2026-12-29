@echo off
rem Из корня проекта, где бы он ни лежал: редактор CLI находит по текущей папке
setlocal & cd /d "%~dp0..\.."
rem ProbeSlowFrames в Play: запись профайлера и проверка кадров каждые 4 секунды, минуту с лишним
unity command script run --file Tools/Unity/ProbeSlowFrames.cs --format json -- --args "[\"start\"]" > nul
for /l %%i in (1,1,16) do (
  timeout /t 4 > nul
  unity command script run --file Tools/Unity/ProbeSlowFrames.cs --format json -- --args "[\"scan\",\"45\"]" >> Logs\slow.txt 2>&1
)
unity command script run --file Tools/Unity/ProbeSlowFrames.cs --format json -- --args "[\"stop\"]" > nul
