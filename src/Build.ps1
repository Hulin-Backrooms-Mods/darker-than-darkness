param([string]$Game = 'D:\SteamLibrary\steamapps\common\Hulin Backrooms RPG', [switch]$Smoke)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'BackroomsRPG_Data\Managed'
$compiler = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$references = @('mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.TextRenderingModule','UnityEngine.UIModule','UnityEngine.UI','UnityEngine.InputLegacyModule','UnityEngine.ImageConversionModule','UnityEngine.ScreenCaptureModule','Backrooms.Data') |
    ForEach-Object { "/reference:$managed\$_.dll" }
& $compiler /nologo /noconfig /nostdlib+ /codepage:65001 /target:library /optimize+ "/out:$PSScriptRoot\DarkerThanDarkness.dll" @references "/reference:$Game\BepInEx\core\BepInEx.dll" "/reference:$Game\BepInEx\core\0Harmony.dll" "/resource:$PSScriptRoot\CrimsonClouds.png,DarkerThanDarkness.CrimsonClouds.png" "$PSScriptRoot\DarkerThanDarkness.cs" "$PSScriptRoot\Visuals.cs" "$PSScriptRoot\Doorkeeper.cs"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
if ($Smoke) {
    & $compiler /nologo "/out:$PSScriptRoot\Smoke.exe" "$PSScriptRoot\Smoke.cs"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & "$PSScriptRoot\Smoke.exe" $Game $PSScriptRoot
    exit $LASTEXITCODE
}
