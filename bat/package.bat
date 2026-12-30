@echo off
rem インストーラーを publish\installer に作る。.NETを含めるかどうかは、実行した後に y / n で選ぶ
setlocal
chcp 932 >nul
cd /d "%~dp0.."

echo MsDiffのインストーラーを作ります。
echo.
echo MsDiffを動かすには、.NET 10が必要です。インストーラーに含めますか？
echo.
echo   y  含める      .NETが入っていないPCでも動きます。ファイルは大きくなります。
echo   n  含めない    ファイルは小さくなります。使うPCに「.NET 10 デスクトップ ランタイム（x64）」が必要です。
echo.

:ask
set "ANSWER="
set /p "ANSWER=y か n を入力して、Enterキーを押してください："
if defined ANSWER set "ANSWER=%ANSWER:"=%"
if /i "%ANSWER%"=="y" goto with_dotnet
if /i "%ANSWER%"=="n" goto without_dotnet
goto ask

:with_dotnet
set "PUBLISH_OPTION=--self-contained"
set "INCLUDE_DOTNET=true"
goto make

:without_dotnet
set "PUBLISH_OPTION=--no-self-contained"
set "INCLUDE_DOTNET=false"
goto make

:make
echo.
echo [1/2] 配布用のビルド
echo 初回は部品のダウンロードがあるため、数分かかることがあります。
rem 前回のファイルが混ざらないように、空のフォルダに作る
if exist publish\installer\files rmdir /s /q publish\installer\files
if exist publish\installer\files goto failed
dotnet publish src\MsDiff.App -c Release -r win-x64 %PUBLISH_OPTION% -p:PublishReadyToRun=true -o publish\installer\files
if errorlevel 1 goto failed

chcp 932 >nul
echo.
echo [2/2] インストーラーの作成
echo ファイルを圧縮するため、1分以上かかることがあります。
dotnet build src\MsDiff.Installer -t:MakeInstaller -p:IncludeDotNet=%INCLUDE_DOTNET% --nologo -tl:off
if errorlevel 1 goto failed

chcp 932 >nul
rmdir /s /q publish\installer\files
rem 日付順に並べた最後のファイルが、今作ったもの
for /f "delims=" %%F in ('dir /b /od publish\installer\*.exe') do set "INSTALLER=%%F"
echo.
echo インストーラーを作りました。
echo %CD%\publish\installer\%INSTALLER%
pause
exit /b 0

:failed
chcp 932 >nul
echo.
echo インストーラーの作成に失敗しました。上のエラーを確認してください。
echo 前に作ったインストーラーを開いているときは、閉じてからもう一度実行してください。
pause
exit /b 1
