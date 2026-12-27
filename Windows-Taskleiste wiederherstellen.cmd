@echo off
rem Letzte Rueckfallebene: beendet VortexUI und blendet die originale Windows-Taskleiste wieder ein.
start "" /wait "%~dp0VortexGuard.exe" --restore
if errorlevel 1 (
  echo Die Taskleiste konnte nicht wiederhergestellt werden.
  echo Mit Strg+Umschalt+Esc den Task-Manager oeffnen, "Windows-Explorer" markieren und "Neu starten" waehlen.
  pause
)