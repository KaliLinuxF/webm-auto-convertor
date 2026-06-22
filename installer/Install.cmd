@echo off
rem WebM Auto-Convertor - one-click installer. Double-click this file.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',('\"' + '%~dp0Install-Service.ps1' + '\"')"
