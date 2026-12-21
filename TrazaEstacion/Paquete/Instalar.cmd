@echo off
rem TRAZA Estación · instalador para las PC de los técnicos. Doble clic y listo.
chcp 65001 >nul
if not exist "%~dp0instalador\instalar.ps1" (
  echo.
  echo  Primero extraiga el .zip completo ^(clic derecho - Extraer todo^) y ejecute Instalar.cmd desde la carpeta extraida.
  echo.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0instalador\instalar.ps1"
echo.
pause
