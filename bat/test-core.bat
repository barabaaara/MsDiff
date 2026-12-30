@echo off
rem 画面を使わない自動テストを実行する
setlocal
chcp 932 >nul
cd /d "%~dp0.."

dotnet test src\MsDiff.slnx -c Release
set "RESULT=%errorlevel%"

chcp 932 >nul
echo.
if "%RESULT%"=="0" (
  echo すべてのテストに成功しました。
) else (
  echo 失敗したテストがあるか、ビルドに失敗しました。上の内容を確認してください。
)
pause
exit /b %RESULT%
