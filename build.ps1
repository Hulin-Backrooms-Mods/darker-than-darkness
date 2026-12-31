param([Parameter(Mandatory=$true)][string]$Game,[string]$WorkshopDll)
$ErrorActionPreference='Stop'
$managed=Join-Path $Game 'BackroomsRPG_Data/Managed'
$assemblies=@('mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.IMGUIModule','UnityEngine.TextRenderingModule','UnityEngine.UIModule','UnityEngine.UI','Unity.InputSystem','UnityEngine.InputLegacyModule','UnityEngine.JSONSerializeModule','UnityEngine.AudioModule','UnityEngine.ImageConversionModule','UnityEngine.ScreenCaptureModule','Backrooms.Data','Newtonsoft.Json')
$refs=$assemblies | Where-Object {Test-Path (Join-Path $managed "$_.dll")} | ForEach-Object {"/reference:$(Join-Path $managed "$_.dll")"}
$refs+=@("/reference:$Game/BepInEx/core/BepInEx.dll","/reference:$Game/BepInEx/core/0Harmony.dll")

$resource = '/resource:'+(Join-Path $PSScriptRoot 'src/CrimsonClouds.png')+',DarkerThanDarkness.CrimsonClouds.png'
$refs += $resource
$sdk=Get-ChildItem "$env:ProgramFiles/dotnet/sdk" -Directory | Sort-Object {[version]($_.Name -replace '-.*','')} -Descending | Select-Object -First 1
$csc=Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll'
$files=@('DarkerThanDarkness.cs','Visuals.cs','Doorkeeper.cs') | ForEach-Object {Join-Path (Join-Path $PSScriptRoot 'src') $_}
$out=Join-Path $PSScriptRoot "DarkerThanDarkness.dll"
& dotnet $csc /nologo /noconfig /nostdlib+ /langversion:latest /codepage:65001 /target:library /optimize+ "/out:$out" @refs @files
if($LASTEXITCODE){throw 'Compilation failed'}
