@echo off
setlocal enabledelayedexpansion

REM ============================================================================
REM vmPing-Neo - Build autocontido (self-contained single-file) para Windows
REM Uso:
REM   build-windows.bat            (gera win-x64 por padrao)
REM   build-windows.bat win-x86    (gera 32-bit)
REM   build-windows.bat win-arm64  (gera ARM64)
REM ============================================================================

set "ROOT_DIR=%~dp0"
set "PROJECT=%ROOT_DIR%vmPing-Neo\vmPing-Neo.csproj"
set "SEED_FILE=%ROOT_DIR%vmPing-Neo\Configuration\vmPing-Neo.seed.xml"
set "LEGACY_SEED_FILE=%ROOT_DIR%vmPing-Neo\Configuration\vmPing.seed.xml"
set "RID=%~1"
if "%RID%"=="" set "RID=win-x64"
set "OUT_DIR=%ROOT_DIR%publish\%RID%"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo [ERRO] .NET SDK nao encontrado no PATH. Instale o .NET 10 SDK para continuar.
    exit /b 1
)

echo.
echo ============================================================================
echo  vmPing-Neo - Build Windows Autocontido (%RID%)
echo ============================================================================
if exist "%SEED_FILE%" (
    echo  Padrao embutido: SIM ^(vmPing-Neo\Configuration\vmPing-Neo.seed.xml^)
) else if exist "%LEGACY_SEED_FILE%" (
    echo  Padrao embutido: SIM ^(vmPing-Neo\Configuration\vmPing.seed.xml^)
) else (
    echo  Padrao embutido: NAO ^(usara configuracao limpa na 1a abertura^)
)
echo  Saida:           %OUT_DIR%
echo ============================================================================
echo.

if exist "%OUT_DIR%" (
    echo Limpando saida anterior...
    rmdir /s /q "%OUT_DIR%"
)

dotnet publish "%PROJECT%" ^
    -c Release ^
    -r %RID% ^
    --self-contained true ^
    -p:PublishSingleFile=true ^
    -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:EnableCompressionInSingleFile=true ^
    -p:DebugType=none ^
    -p:DebugSymbols=false ^
    -o "%OUT_DIR%"

if errorlevel 1 (
    echo.
    echo [ERRO] Falha ao gerar o build autocontido.
    exit /b 1
)

echo.
if exist "%OUT_DIR%\vmPing-Neo.exe" (
    for %%I in ("%OUT_DIR%\vmPing-Neo.exe") do set "EXE_SIZE=%%~zI"
    set /a "EXE_MB=!EXE_SIZE! / 1048576"
    echo [OK] Build concluido com sucesso.
    echo      Executavel: %OUT_DIR%\vmPing-Neo.exe ^(~!EXE_MB! MB / !EXE_SIZE! bytes^)
) else (
    echo [AVISO] Publish concluiu, mas vmPing-Neo.exe nao foi encontrado em "%OUT_DIR%".
)
echo.
endlocal
exit /b 0
