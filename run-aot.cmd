@echo off
rem Publishes Metaxa.Web with AOT + SIMD (Release) and serves it on http://localhost:5180.
rem   run-aot.cmd          publish (about 2 minutes), then serve
rem   run-aot.cmd serve    serve the last publish without publishing again
rem   set PORT=9000 before it to use another port (8080 is reserved by Windows here). Ctrl+C stops the server.
setlocal
cd /d "%~dp0"
if "%PORT%"=="" set PORT=5180

if /i not "%~1"=="serve" (
    echo Publishing Metaxa.Web: Release, AOT + SIMD, about 2 minutes...
    dotnet publish Metaxa.Web\Metaxa.Web.csproj -c Release -o publish
    if errorlevel 1 (
        echo Publish failed.
        exit /b 1
    )
)
if not exist publish\wwwroot\index.html (
    echo Nothing published yet: run run-aot.cmd without "serve" first.
    exit /b 1
)

echo.
echo Serving publish\wwwroot on http://localhost:%PORT%/  (Ctrl+C stops)
rem open the browser a moment later, when the server listens
start "" /b powershell -NoProfile -Command "Start-Sleep -Seconds 2; Start-Process 'http://localhost:%PORT%/'"
python -m http.server %PORT% --bind 127.0.0.1 -d publish\wwwroot
