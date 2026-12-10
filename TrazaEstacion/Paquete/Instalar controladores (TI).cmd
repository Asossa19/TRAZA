@echo off
rem Solo si Instalar.cmd no pudo instalar los controladores (el usuario no es administrador). Pide permiso de administrador.
chcp 65001 >nul
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process powershell -Verb RunAs -Wait -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File \"%~dp0instalador\controladores.ps1\" -Pausa'"
