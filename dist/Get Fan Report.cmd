@echo off
REM Runs the collector (self-elevates via UAC) and opens the report.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0collect.ps1"
