@echo off
rem 起動時間の原因を調べるために、条件を変えて起動時間を測る。合否は判定しない
setlocal
chcp 932 >nul
cd /d "%~dp0.."

echo 条件を変えながら、MsDiffの起動と終了を18回繰り返します。1分ほどかかります。
echo.
echo   - 正しく測るため、終わるまでほかの操作をしないでください。
echo   - 画面をロックしたり、リモートデスクトップを最小化したりしないでください。
echo.
echo 何かキーを押すと始まります。やめるときは、このウィンドウを閉じてください。
pause >nul

echo.
call "%~dp0publish.bat" nopause
if errorlevel 1 goto failed

dotnet test src\MsDiff.UiTests -c Release --filter "TestCategory=Measurement"
set "RESULT=%errorlevel%"

chcp 932 >nul
echo.
if "%RESULT%"=="0" (
  echo 計測が終わりました。結果は次のファイルにあります。
  echo %CD%\src\MsDiff.UiTests\TestResults\画面\結果.txt
) else (
  echo 計測に失敗しました。上の内容を確認してください。
)
pause
exit /b %RESULT%

:failed
pause
exit /b 1
