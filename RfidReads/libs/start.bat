REM when run as admin,into the current direcotry

cd /d %~dp0
.\runtime\bin\java.exe -jar ds-sdk-admin.jar --server.port=8000
pause
