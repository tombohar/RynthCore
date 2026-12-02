# Build-SehTrampoline.ps1
# Compiles RynthCore.SehTrampoline.dll (x86 MSVC) and copies to the runtime.
# Run from anywhere. The compiler, in this order:
#   1. one already set up in this shell: an x86-targeting cl.exe on PATH with
#      INCLUDE and LIB set (an "x86 Native Tools" prompt, or a portable MSVC
#      toolchain, so no Visual Studio install is needed; GitHub RynthCore PR 3
#      by Raajik);
#   2. Visual Studio's C++ tools, found via vswhere.
# -NoDeploy: build into bin\ only; leave C:\Games\RynthCore\Runtime untouched.

param([switch]$NoDeploy)

$ErrorActionPreference = "Stop"

$cl = $null
$clOnPath = Get-Command cl.exe -ErrorAction SilentlyContinue
# An x64-targeting prompt's cl.exe would fail at /MACHINE:X86: only take an x86 one.
$clTargetsX86 = $clOnPath -and ($env:VSCMD_ARG_TGT_ARCH -eq "x86" -or $clOnPath.Source -match '\\x86\\cl\.exe$')
if ($clTargetsX86 -and $env:INCLUDE -and $env:LIB) {
    $cl = $clOnPath.Source
    Write-Host "Using the MSVC set up in this shell: $cl"
} else {
    $vswhere = "C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe"
    $vsPath = $null
    if (Test-Path -LiteralPath $vswhere) {
        $vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 `
            -property installationPath 2>$null
    }

    if (-not $vsPath) {
        Write-Error ("No x86 C++ compiler found. Either run this from a shell with an x86-targeting cl.exe " +
                     "on PATH and INCLUDE/LIB set, or install Visual Studio with the C++ desktop workload.")
        exit 1
    }

    $vcVer    = (Get-ChildItem "$vsPath\VC\Tools\MSVC" | Sort-Object Name -Descending | Select-Object -First 1).Name
    $vcBase   = "$vsPath\VC\Tools\MSVC\$vcVer"
    $cl       = "$vcBase\bin\Hostx86\x86\cl.exe"
    $sdkVer   = (Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\Include" | Sort-Object Name -Descending | Select-Object -First 1).Name
    $sdkInc   = "C:\Program Files (x86)\Windows Kits\10\Include\$sdkVer"
    $sdkLib   = "C:\Program Files (x86)\Windows Kits\10\Lib\$sdkVer"

    $env:INCLUDE = "$vcBase\include;$sdkInc\ucrt;$sdkInc\um;$sdkInc\shared"
    $env:LIB     = "$vcBase\lib\x86;$sdkLib\ucrt\x86;$sdkLib\um\x86"
}

$src  = $PSScriptRoot
$out  = Join-Path $src "bin"
New-Item -ItemType Directory -Path $out -Force | Out-Null

Write-Host "Compiling SehTrampoline.c (x86) with $cl ..."
Set-Location $out
& $cl /nologo /O2 /MT /GS- /LD /W3 "$src\SehTrampoline.c" `
    /link /MACHINE:X86 /OUT:"$out\RynthCore.SehTrampoline.dll"
if ($LASTEXITCODE -ne 0) { Write-Error "Compilation failed."; exit $LASTEXITCODE }

$size = (Get-Item "$out\RynthCore.SehTrampoline.dll").Length
Write-Host "Built: RynthCore.SehTrampoline.dll ($size bytes)"
if ($NoDeploy) { return }

$runtimeDst = "C:\Games\RynthCore\Runtime\RynthCore.SehTrampoline.dll"
Copy-Item "$out\RynthCore.SehTrampoline.dll" $runtimeDst -Force
Write-Host "Deployed to $runtimeDst"
