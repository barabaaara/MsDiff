@echo off
rem すべての自動テスト（画面を使わないテストと、画面を操作するテスト）を実行する
setlocal
chcp 932 >nul
cd /d "%~dp0.."

echo すべての自動テストを始めます。8分ほどかかります。途中から画面を操作します。
echo.
echo   - 終わるまで、マウスとキーボードに触らないでください。
echo   - 画面をロックしたり、リモートデスクトップを最小化したりしないでください。
echo   - クリップボードの中身は上書きされます。
echo   - WordとPowerPointが裏で動きます。開いている文書は、先に保存してください。
echo.
echo 何かキーを押すと始まります。やめるときは、このウィンドウを閉じてください。
pause >nul

echo.
echo [1/3] 画面を使わないテスト
dotnet test src\MsDiff.slnx -c Release
set "CORE_RESULT=%errorlevel%"

chcp 932 >nul
echo.
echo [2/3] 配布用のビルド
set "UI_RESULT=1"
call "%~dp0publish.bat" nopause
if errorlevel 1 goto summary

echo.
echo [3/3] 画面を操作するテスト
set "MSDIFF_TEST_PUBLISHED=1"
dotnet test src\MsDiff.UiTests -c Release --filter "TestCategory!=Measurement"
set "UI_RESULT=%errorlevel%"

:summary
chcp 932 >nul
echo.
echo ---- 結果 ----
if "%CORE_RESULT%"=="0" (echo 画面を使わないテスト：成功) else (echo 画面を使わないテスト：失敗)
if "%UI_RESULT%"=="0" (echo 画面を操作するテスト：成功) else (echo 画面を操作するテスト：失敗)
echo.
echo 画面を操作するテストの結果と画像は、次のフォルダにあります。
echo %CD%\src\MsDiff.UiTests\TestResults\画面
pause
if not "%CORE_RESULT%"=="0" exit /b %CORE_RESULT%
exit /b %UI_RESULT%
