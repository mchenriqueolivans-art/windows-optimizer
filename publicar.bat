@echo off
rem Gera o BLACK HOLE pronto para levar a outro PC (substitui o antigo publicar do RESET EXPLODE).
rem Todo o trabalho esta em publish.ps1: BlackHole.exe + DLLs nativas em ..\BlackHole-dist e um .zip.
rem Na outra maquina: extrair a pasta inteira e rodar "BlackHole.exe --install".
cd /d "%~dp0"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0publish.ps1" -Zip %*
if errorlevel 1 (
    echo.
    echo FALHOU. Veja os erros acima. Nada foi distribuido.
    pause
    exit /b 1
)
pause
