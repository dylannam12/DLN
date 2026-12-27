@echo off
rem Crea dist\DLN.exe. Necesita el SDK de .NET 10 instalado.
cd /d "%~dp0"
dotnet publish src\DLN\DLN.csproj -c Release -o dist --nologo
pause
