@echo off
rem 画面を操作する自動テストを、配布用のビルドに対して実行する
rem   test-ui.bat         すべて実行する
rem   test-ui.bat 詳細欄   名前に「詳細欄」を含むテストだけを実行する
setlocal
chcp 932 >nul
cd /d "%~dp0.."
set FILTER=--filter "TestCategory!=Measurement"
if not "%~1"=="" set FILTER=--filter "FullyQualifiedName~%~1&TestCategory!=Measurement"

echo 画面を操作する自動テストを始めます。すべて実行すると、7分ほどかかります。
echo.
echo   - 終わるまで、マウスとキーボードに触らないでください。
echo   - 画面をロックしたり、リモートデスクトップを最小化したりしないでください。
echo   - クリップボードの中身は上書きされます。
echo   - WordとPowerPointが裏で動きます。開いている文書は、先に保存してください。
echo.
echo 何かキーを押すと始まります。やめるときは、このウィンドウを閉じてください。
pause >nul

echo.
call "%~dp0publish.bat" nopause
if errorlevel 1 goto failed

set "MSDIFF_TEST_PUBLISHED=1"
dotnet test src\MsDiff.UiTests -c Release %FILTER%
set "RESULT=%errorlevel%"

chcp 932 >nul
echo.
if "%RESULT%"=="0" (
  echo 失敗したテストはありません。
) else (
  echo 失敗したテストがあるか、ビルドに失敗しました。上の内容を確認してください。
)
echo 結果と画面の画像は、次のフォルダにあります。
echo %CD%\src\MsDiff.UiTests\TestResults\画面
pause
exit /b %RESULT%

:failed
pause
exit /b 1
