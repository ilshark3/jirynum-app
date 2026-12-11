@echo off
rem Version optimisée (ReadyToRun : moins de compilation à l'exécution, donc moins de RAM et démarrage plus rapide)
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o dist
echo.
echo Termine : dist\WallSwitch.exe  (necessite le runtime .NET Desktop 10)
pause
