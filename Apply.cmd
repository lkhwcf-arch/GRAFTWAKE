@echo off
cd /d "%~dp0"
if not exist "Assets\3.Script\Client\Lan\LanWorld.cs" goto wrong
git apply --check "ShadowSpawn.patch" || goto fail
git apply "ShadowSpawn.patch" || goto fail
echo Applied. Review git status and open Unity.
pause
exit /b 0
:wrong
echo Place this file and ShadowSpawn.patch beside Assets in your GRAFTWAKE project.
:fail
echo Not applied. Check branch and local changes.
pause
exit /b 1
