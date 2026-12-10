@echo off
setlocal
pushd "%~dp0"
where node.exe >nul 2>nul
if errorlevel 1 goto bundled
node.exe install.mjs
goto finish
:bundled
for /d %%I in (F:\*) do if exist "%%~fI\DeepSeek Harness.exe" if exist "%%~fI\resources\runtime\primary-runtime\dependencies\node\bin\node.exe" (
  "%%~fI\resources\runtime\primary-runtime\dependencies\node\bin\node.exe" install.mjs
  goto finish
)
echo Node.js was not found.
popd
pause
exit /b 1
:finish
set "rc=%errorlevel%"
popd
pause
exit /b %rc%
