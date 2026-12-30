@echo off
rem MsDiffを起動する
rem   run.bat                          ファイルを指定せずに起動する
rem   run.bat 左のファイル 右のファイル  2つのファイルを比べる。2つのファイルをこのバッチにドロップしてもよい
setlocal
chcp 932 >nul
set "LEFT_FILE="
set "RIGHT_FILE="
if not "%~1"=="" set "LEFT_FILE=%~f1"
if not "%~2"=="" set "RIGHT_FILE=%~f2"
cd /d "%~dp0.."

echo 変更があれば、先にビルドします。
dotnet build src\MsDiff.App -c Release --nologo -v quiet
if errorlevel 1 goto failed

start "" "src\MsDiff.App\bin\Release\net10.0-windows\MsDiff.exe" "%LEFT_FILE%" "%RIGHT_FILE%"
exit /b 0

:failed
chcp 932 >nul
echo.
echo ビルドに失敗しました。上のエラーを確認してください。
echo MsDiffを開いているときは、閉じてからもう一度実行してください。
pause
exit /b 1
