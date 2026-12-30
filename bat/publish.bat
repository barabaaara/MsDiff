@echo off
rem 配布用のビルドを publish\MsDiff に作る。.NETを同梱し、起動が速くなるように事前コンパイルする
rem   publish.bat nopause   終わった後にキー入力を待たない（ほかのバッチから呼ぶときに使う）
setlocal
chcp 932 >nul
cd /d "%~dp0.."

echo 配布用のビルドを作ります。初回は部品のダウンロードがあるため、数分かかることがあります。
dotnet publish src\MsDiff.App -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -o publish\MsDiff
set "RESULT=%errorlevel%"

chcp 932 >nul
echo.
if "%RESULT%"=="0" (
  echo 配布用のビルドを作りました。
  echo %CD%\publish\MsDiff
) else (
  echo 配布用のビルドに失敗しました。上のエラーを確認してください。
  echo MsDiffを開いているときは、閉じてからもう一度実行してください。
)
if /i not "%~1"=="nopause" pause
exit /b %RESULT%
