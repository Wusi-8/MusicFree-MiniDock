# SPDX-License-Identifier: GPL-3.0-only
[CmdletBinding()]
param([string]$SdkRoot)
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'Install .NET Framework 4.8 on 64-bit Windows.' }

$roots = @($SdkRoot)
if (!$SdkRoot) {
    $registered = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots' -ErrorAction SilentlyContinue
    $roots = @($env:WindowsSdkDir, $registered.KitsRoot10, "${env:ProgramFiles(x86)}\Windows Kits\10")
}
$metadata = $roots | Where-Object { $_ } | ForEach-Object {
    Get-ChildItem -Path (Join-Path $_ 'UnionMetadata\*\Windows.winmd') -File -ErrorAction SilentlyContinue
} | Where-Object {
    $_.Directory.Name -match '^10\.0\.\d+\.\d+$' -and [version]$_.Directory.Name -ge [version]'10.0.17763.0'
} | Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1
if (!$metadata) { throw 'Windows SDK 10.0.17763.0 or later required. Use -SdkRoot to specify its root folder.' }

$bin = Join-Path $PSScriptRoot 'bin'
[void][IO.Directory]::CreateDirectory($bin)
$main = Join-Path $PSScriptRoot 'src\MusicFreeMini.cs'
$setup = Join-Path $PSScriptRoot 'src\MiniSetup.cs'
$tests = Join-Path $PSScriptRoot 'tests\Tests.cs'
$flags = @(
    '/nologo', '/codepage:65001', '/utf8output', '/optimize+', '/warn:4',
    '/r:System.Runtime.dll', '/r:System.Runtime.InteropServices.WindowsRuntime.dll',
    '/r:System.Runtime.WindowsRuntime.dll', '/r:System.Web.Extensions.dll',
    "/r:$fx\WPF\UIAutomationClient.dll", "/r:$fx\WPF\UIAutomationTypes.dll",
    "/r:$fx\WPF\WindowsBase.dll", "/r:$($metadata.FullName)"
)
$runner = Join-Path $bin 'MiniTests.exe'
& $csc @flags /target:exe /main:Tests "/out:$runner" $main $setup $tests
if ($LASTEXITCODE) { throw 'Test build failed.' }
& $runner
if ($LASTEXITCODE) { throw 'Tests failed.' }
$output = Join-Path $bin 'MusicFreeMini.exe'
& $csc @flags /target:winexe "/out:$output" $main $setup
if ($LASTEXITCODE) { throw 'Build failed.' }
Write-Output "Built $output"
