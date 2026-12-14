# SPDX-License-Identifier: GPL-3.0-only
# Developer tool. Create a release only from tested sources.
[CmdletBinding()]
param([string]$SdkRoot)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -SdkRoot $SdkRoot
Add-Type -AssemblyName System.IO.Compression.FileSystem
$bin = Join-Path $PSScriptRoot 'bin'
$version = '1.0.0-beta'
$sourceName = 'MusicFree-MiniDock-source.zip'
$runtimeName = "MusicFree-MiniDock-$version-Windows-x64.zip"

function Write-MiniDockPackage([string]$Name, [string[]]$Items) {
    $staging = Join-Path $bin ([Guid]::NewGuid().ToString('N') + '.tmp')
    $destination = Join-Path $bin $Name
    try {
        $zip = [IO.Compression.ZipFile]::Open($staging,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($item in $Items) {
                $inputPath = Join-Path $PSScriptRoot $item
                $entry = 'MusicFree-MiniDock/' + ($item -replace '^bin/', '')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$inputPath,$entry)
            }
        } finally { $zip.Dispose() }
        [IO.File]::Copy($staging,$destination,$true)
        Get-FileHash -LiteralPath $destination
    } finally { if (Test-Path -LiteralPath $staging) { Remove-Item -LiteralPath $staging } }
}
$common = @('README.md','README.en.md','LICENSE','Install.cmd','Uninstall.cmd')
Write-MiniDockPackage $sourceName ($common + @(
    'src/MusicFreeMini.cs','src/MiniSetup.cs','tests/Tests.cs','build.ps1','package.ps1','.gitignore','.gitattributes'
))
Write-MiniDockPackage $runtimeName ($common + @('bin/MusicFreeMini.exe',"bin/$sourceName"))
