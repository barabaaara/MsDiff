@echo off
rem MsDiffをビルドする
setlocal
chcp 932 >nul
cd /d "%~dp0.."

dotnet build src\MsDiff.slnx -c Release
set "RESULT=%errorlevel%"

chcp 932 >nul
echo.
if "%RESULT%"=="0" (
  echo ビルドに成功しました。
) else (
  echo ビルドに失敗しました。上のエラーを確認してください。
  echo MsDiffを開いているときは、閉じてからもう一度実行してください。
)
pause
exit /b %RESULT%
