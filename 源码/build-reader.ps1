param([switch]$Test, [string]$ReleaseName = '阅视听.exe')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$sdk = (dotnet --list-sdks | Select-Object -Last 1)
if ($sdk -notmatch '^([^ ]+) \[(.+)\]') { throw 'Building requires a .NET SDK.' }
$csc = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$ref = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (!(Test-Path -LiteralPath "$ref\PresentationFramework.dll")) { throw 'Install .NET Framework 4.8 targeting pack.' }
$refs = 'mscorlib','System','System.Core','System.Xml','System.Runtime.Serialization','System.Net.Http','System.Web.Extensions','System.IO.Compression','System.Xaml','WindowsBase','PresentationCore','PresentationFramework' | ForEach-Object { "/r:$ref\$_.dll" }
$viewer = Join-Path $root '组件\原站阅读器'
$readerOut = Join-Path $viewer 'Yst.Reader.pending.dll'
& dotnet $csc /nologo /noconfig /nostdlib+ /utf8output /langversion:latest /target:library /optimize+ /deterministic+ "/out:$readerOut"  $refs "/r:$viewer\Microsoft.Web.WebView2.Core.dll" "/r:$viewer\Microsoft.Web.WebView2.Wpf.dll" "$PSScriptRoot\原站阅读器\Reader.cs"
if ($LASTEXITCODE -ne 0) { throw 'Source reader build failed.' }
Copy-Item -LiteralPath $readerOut -Destination (Join-Path $viewer 'Yst.Reader.dll') -Force
Remove-Item -LiteralPath $readerOut
