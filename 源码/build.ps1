param([switch]$Test, [string]$ReleaseName = '阅视听.exe')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$sdk = (dotnet --list-sdks | Select-Object -Last 1)
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Building requires a .NET SDK.' }
$csc = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$ref = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (!(Test-Path -LiteralPath "$ref\PresentationFramework.dll")) { throw 'Install .NET Framework 4.8 targeting pack.' }
$refs = 'mscorlib','System','System.Core','System.Security','System.Xml','System.Runtime.Serialization','System.Net.Http','System.Web.Extensions','System.IO.Compression','System.Xaml','WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/r:$ref\$_.dll" }
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' | ForEach-Object FullName)
$refs += "/resource:$PSScriptRoot\zxing.dll,PhoneQrLibrary", "/resource:$PSScriptRoot\PhoneUpload.html,PhoneUpload", "/resource:$PSScriptRoot\参考译名.tsv,TitleHints", "/resource:$PSScriptRoot\书目版本.tsv,BookTranslations"
if ($Test) { $out = Join-Path $root '测试\Journal.Tests.exe'; $entry = 'Journal.Checks'; $target = 'exe'; $sources += Join-Path $root '测试\Checks.cs' } else { $out = Join-Path $root $ReleaseName; $entry = 'Journal.Program'; $target = 'winexe' }
$logo = "/resource:$PSScriptRoot\Logo.png,AppLogo"
$refs += "/resource:$PSScriptRoot\海岸-日.jpg,CoastDay", "/resource:$PSScriptRoot\海岸-夜.jpg,CoastNight"
& dotnet $csc /nologo /noconfig /nostdlib+ /utf8output /langversion:latest /optimize+ /deterministic+ /platform:anycpu "/target:$target" "/main:$entry" "/out:$out" "/win32icon:$PSScriptRoot\Journal.ico" "/win32manifest:$PSScriptRoot\app.manifest" "/resource:$PSScriptRoot\Theme.xaml,Theme" "/resource:$PSScriptRoot\人物署名.tsv,PersonCredits" $logo $refs $sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Write-Output "Built $out"
