@echo off
rem Builds and runs the tests; they use a temporary data folder, not the real one
dotnet run --project "%~dp0tests\Shade.Tests.csproj" -c Release
