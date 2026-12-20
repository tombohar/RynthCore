<#
.SYNOPSIS
    Builds the engine's 32-bit cimgui.dll from pinned upstream sources.

.DESCRIPTION
    Fetches cimgui at tag 1.91.6dock (and its Dear ImGui submodule) into
    native\cimgui\_src, verifies both commits, fetches ImGuiColorTextEdit
    (santaclose fork, the Meta/Lua source editor) into native\cimgui\_textedit
    at a pinned commit and applies native\cimgui\textedit-rynth.patch, builds
    with MSVC via CMake (Win32, Release, static CRT) using
    native\cimgui\CMakeLists.txt, and copies
    the result to src\RynthCore.Engine\Native\cimgui.dll.

    Why a custom build: ImGui.NET 1.91.6.1 treats ImTextureID as a pointer,
    but Dear ImGui 1.91.6 defaults it to a 64-bit integer, so on x86 the stock
    NuGet cimgui.dll does not match the wrapper (see native\cimgui\rynth_imconfig.h).

    Needs git and Visual Studio 2022 (Build Tools is enough) with the C++
    workload; CMake is taken from PATH or from the VS install.

.PARAMETER Clean
    Delete the CMake build directory first.

.PARAMETER Arch
    Win32 (default): the engine's 32-bit DLL, src\RynthCore.Engine\Native\cimgui.dll.
    x64: the 64-bit DLL for rynth-host and the headless client, src\RynthCore.HostUi\Native\x64\cimgui.dll.
    Same sources and config (soft asserts: ImGui.NET's stock x64 cimgui raises a failed IM_ASSERT
    with a C runtime message box, which hangs a process nobody watches).

.PARAMETER NoTextEdit
    Leave ImGuiColorTextEdit out (no _textedit fetch). Only for -Arch x64: the engine needs it.
#>
[CmdletBinding()]
param(
    [switch]$Clean,
    [ValidateSet('Win32', 'x64')][string]$Arch = 'Win32',
    [switch]$NoTextEdit
)
if ($NoTextEdit -and $Arch -ne 'x64') { throw '-NoTextEdit is for -Arch x64 only: the engine needs the text editor.' }

$ErrorActionPreference = 'Stop'

$Tag = '1.91.6dock'
$CimguiCommit = '970c614802935f51f451aa21ae06e838bdcf9349'
$ImguiCommit = '947aa9c9722bd6ff740dd757da609ff41f4d3ba3'
$TextEditCommit = '264bee49ddc3c789b05d928d09c628649458da47'

$repoRoot = Split-Path -Parent $PSScriptRoot
$nativeDir = Join-Path $repoRoot 'native\cimgui'
$srcDir = Join-Path $nativeDir '_src'
$textEditDir = Join-Path $nativeDir '_textedit'
$textEditPatch = Join-Path $nativeDir 'textedit-rynth.patch'
$buildDir = Join-Path $nativeDir $(if ($Arch -eq 'x64') { '_build-x64' } else { '_build' })
$outDll = if ($Arch -eq 'x64') { Join-Path $repoRoot 'src\RynthCore.HostUi\Native\x64\cimgui.dll' }
          else { Join-Path $repoRoot 'src\RynthCore.Engine\Native\cimgui.dll' }

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit $LASTEXITCODE)" }
}

# ---- Sources ----
if (-not (Test-Path -LiteralPath $srcDir)) {
    Write-Host "Fetching cimgui $Tag ..."
    Invoke-Checked 'git clone' { git clone -q --depth 1 --branch $Tag --recurse-submodules --shallow-submodules https://github.com/cimgui/cimgui $srcDir }
}
$head = (git -C $srcDir rev-parse HEAD).Trim()
$imguiHead = (git -C (Join-Path $srcDir 'imgui') rev-parse HEAD).Trim()
if ($head -ne $CimguiCommit) { throw "native\cimgui\_src is at $head, expected $CimguiCommit ($Tag). Delete _src and rerun." }
if ($imguiHead -ne $ImguiCommit) { throw "native\cimgui\_src\imgui is at $imguiHead, expected $ImguiCommit. Delete _src and rerun." }

# ImGuiColorTextEdit: no submodules (its Boost.Regex is replaced by
# textedit_shim\boost\regex.hpp). LF checkout so the committed patch applies.
if (-not $NoTextEdit) {
    if (-not (Test-Path -LiteralPath $textEditDir)) {
        Write-Host "Fetching ImGuiColorTextEdit $TextEditCommit ..."
        Invoke-Checked 'git clone (textedit)' { git -c core.autocrlf=false clone -q --no-checkout https://github.com/santaclose/ImGuiColorTextEdit $textEditDir }
        Invoke-Checked 'git checkout (textedit)' { git -C $textEditDir -c core.autocrlf=false checkout -q $TextEditCommit }
    }
    $teHead = (git -C $textEditDir rev-parse HEAD).Trim()
    if ($teHead -ne $TextEditCommit) { throw "native\cimgui\_textedit is at $teHead, expected $TextEditCommit. Delete _textedit and rerun." }
    git -C $textEditDir apply --reverse --check $textEditPatch 2>$null
    if ($LASTEXITCODE -ne 0) {
        Invoke-Checked 'git apply (textedit patch)' { git -C $textEditDir apply $textEditPatch }
    }
}

# ---- Build ----
# CMake (native\cimgui\CMakeLists.txt) when there is one; otherwise MSVC directly with the same sources,
# defines and flags (a Visual Studio without its CMake component).
$cmake = (Get-Command cmake -ErrorAction SilentlyContinue).Source
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $cmake -and $vs) {
    $vsCmake = Join-Path $vs 'Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe'
    if (Test-Path -LiteralPath $vsCmake) { $cmake = $vsCmake }
}

if ($Clean -and (Test-Path -LiteralPath $buildDir)) { Remove-Item -LiteralPath $buildDir -Recurse -Force }

if ($cmake) {
    $textEditFlag = if ($NoTextEdit) { 'OFF' } else { 'ON' }
    Invoke-Checked 'cmake configure' { & $cmake -S $nativeDir -B $buildDir -G 'Visual Studio 17 2022' -A $Arch "-DRYNTH_TEXTEDIT=$textEditFlag" }
    Invoke-Checked 'cmake build' { & $cmake --build $buildDir --config Release }
} else {
    if (-not $vs) { throw 'Visual Studio with the C++ x86/x64 tools was not found.' }
    $vcVer = (Get-ChildItem "$vs\VC\Tools\MSVC" | Sort-Object Name -Descending | Select-Object -First 1).Name
    $vcBase = "$vs\VC\Tools\MSVC\$vcVer"
    $kits = "${env:ProgramFiles(x86)}\Windows Kits\10"
    $sdkVer = (Get-ChildItem "$kits\Include" | Sort-Object Name -Descending | Select-Object -First 1).Name
    $libArch = if ($Arch -eq 'x64') { 'x64' } else { 'x86' }
    $cl = if ($Arch -eq 'x64') { "$vcBase\bin\Hostx64\x64\cl.exe" } else { "$vcBase\bin\Hostx64\x86\cl.exe" }
    if (-not (Test-Path -LiteralPath $cl)) { throw "No $libArch compiler at $cl" }
    $env:INCLUDE = "$vcBase\include;$kits\Include\$sdkVer\ucrt;$kits\Include\$sdkVer\um;$kits\Include\$sdkVer\shared"
    $env:LIB = "$vcBase\lib\$libArch;$kits\Lib\$sdkVer\ucrt\$libArch;$kits\Lib\$sdkVer\um\$libArch"
    $sources = @("$srcDir\cimgui.cpp", "$srcDir\imgui\imgui.cpp", "$srcDir\imgui\imgui_draw.cpp", "$srcDir\imgui\imgui_demo.cpp",
                 "$srcDir\imgui\imgui_tables.cpp", "$srcDir\imgui\imgui_widgets.cpp", "$nativeDir\rynth_cimgui_ext.cpp")
    $defines = @('/DIMGUI_USER_CONFIG=\"rynth_imconfig.h\"', '/DIMGUI_DISABLE_OBSOLETE_FUNCTIONS=1',
                 '"/DIMGUI_IMPL_API=extern \"C\" __declspec(dllexport)"', '/DNDEBUG')
    if (-not $NoTextEdit) {
        $sources += @("$textEditDir\TextEditor.cpp", "$textEditDir\LanguageDefinitions.cpp", "$nativeDir\rynth_textedit_ext.cpp")
        $defines += '/DRYNTH_TEXTEDIT=1'
    }
    $includes = @($nativeDir, $srcDir, "$srcDir\imgui", $textEditDir, "$nativeDir\textedit_shim") | ForEach-Object { "/I`"$_`"" }
    $obj = Join-Path $buildDir 'obj'
    $release = Join-Path $buildDir 'Release'
    New-Item -ItemType Directory -Force -Path $obj, $release | Out-Null
    # The same as the CMake Release build: C++17, /O2, static CRT, /EHsc; the text editor's warnings off.
    $rsp = @('/nologo', '/c', '/std:c++17', '/O2', '/Ob2', '/MT', '/EHsc', '/GR', '/W3', '/wd4244', '/wd4267', '/wd4018', '/wd4305',
             "/Fo`"$obj\\`"") + $defines + $includes + ($sources | ForEach-Object { "`"$_`"" })
    Set-Content -LiteralPath "$buildDir\compile.rsp" -Value $rsp -Encoding ASCII
    Write-Host "Compiling cimgui ($Arch) with $cl ..."
    Invoke-Checked 'cl (compile)' { & $cl "@$buildDir\compile.rsp" }
    $machine = if ($Arch -eq 'x64') { 'X64' } else { 'X86' }
    $link = (Split-Path -Parent $cl) + '\link.exe'
    Invoke-Checked 'link' { & $link /nologo /DLL "/MACHINE:$machine" "/OUT:$release\cimgui.dll" "/IMPLIB:$obj\cimgui.lib" (Get-ChildItem "$obj\*.obj").FullName imm32.lib }
}

$built = Join-Path $buildDir 'Release\cimgui.dll'
if (-not (Test-Path -LiteralPath $built)) { throw "Build produced no $built" }

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outDll) | Out-Null
Copy-Item -LiteralPath $built -Destination $outDll -Force
$size = (Get-Item -LiteralPath $outDll).Length
Write-Host "cimgui.dll ($size bytes) -> $outDll"
