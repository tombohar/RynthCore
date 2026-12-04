# Fetch-Dxvk.ps1
# Downloads the PINNED DXVK release (3.1.1) and stages x32/d3d9.dll into the launcher's cache folder
# (default: <RynthCore>\Runtime\dxvk). Same pin and checks as the launcher's "Fetch DXVK" button
# (C# twin: src\RynthCore.App\DxvkPackageService.cs), same cache layout (d3d9.dll + manifest.json).
#
#   .\scripts\Fetch-Dxvk.ps1
#   .\scripts\Fetch-Dxvk.ps1 -Target "D:\RynthCore\Runtime\dxvk"
#
# There is no "latest" and no -Version: the only archive this script accepts is the one whose size
# and SHA-256 are pinned below. A mismatch deletes the download and installs nothing. Nothing in the
# installer or a release runs this; it only runs when you start it.

param(
    [string]$Target = ""
)

$ErrorActionPreference = "Stop"

$PinVersion = "3.1.1"
$PinArchive = "dxvk-3.1.1.tar.gz"
$PinUrl     = "https://github.com/doitsujin/dxvk/releases/download/v3.1.1/dxvk-3.1.1.tar.gz"
$PinSize    = 18041512
$PinSha256  = "40565b4a724aadc4433fa4e010b4b23916d9b1f1baeee64e17186db94f54e608"
$MaxBytes   = 40MB
# Windows' own bsdtar: a GNU tar earlier on PATH (Git for Windows) reads "C:\..." as a remote host.
$Tar = Join-Path $env:SystemRoot "System32\tar.exe"
if (-not (Test-Path -LiteralPath $Tar)) { $Tar = "tar" }
$AllowedHosts = @("github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com", "github-releases.githubusercontent.com")

function Assert-AllowedUri([Uri]$Uri, [bool]$First) {
    if ($Uri.Scheme -ne "https") { throw "refusing $Uri : not https" }
    if (-not $Uri.IsDefaultPort) { throw "refusing $Uri : non-standard port" }
    if ($Uri.UserInfo) { throw "refusing $Uri : credentials in the address" }
    if ($AllowedHosts -notcontains $Uri.Host.ToLowerInvariant()) { throw "refusing $Uri : not a GitHub release host" }
    if ($First -and $Uri.Host.ToLowerInvariant() -ne "github.com") { throw "the pinned address must be on github.com" }
}

# Rejects names that could leave the extraction folder; a hostile archive is refused whole.
function Test-DxvkEntryNames([string[]]$Names) {
    foreach ($n in $Names) {
        if ([string]::IsNullOrEmpty($n)) { throw "archive has an entry with an empty name" }
        if ($n -match '[\x00-\x1f\\:|*?"<>]') { throw "archive entry '$n' has a forbidden character" }
        if ($n.StartsWith("/")) { throw "archive entry '$n' is an absolute path" }
        if (($n -split "/") -contains "..") { throw "archive entry '$n' escapes its folder (path traversal)" }
    }
}

# Size and SHA-256 of the archive against the pin, BEFORE anything is extracted.
function Assert-ArchiveMatchesPin([string]$Path, [long]$Size, [string]$Sha256) {
    $actualSize = (Get-Item -LiteralPath $Path).Length
    if ($actualSize -ne $Size) { throw "download is $actualSize bytes, expected $Size" }
    $actualHash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualHash -ne $Sha256.ToLowerInvariant()) { throw "SHA-256 mismatch (got $actualHash, expected $Sha256)" }
}

# Extracts only <top>/x32/d3d9.dll (named exactly) into $Dest and returns its path.
function Expand-DxvkD3d9([string]$Archive, [string]$Dest) {
    $names = @(& $Tar -tzf $Archive)
    if ($LASTEXITCODE -ne 0) { throw "archive could not be read" }
    Test-DxvkEntryNames $names
    $hits = @($names | Where-Object { $_ -match '^(\./)?([^/]+/)?x32/d3d9\.dll$' })
    if ($hits.Count -eq 0) { throw "archive does not contain x32/d3d9.dll" }
    if ($hits.Count -gt 1) { throw "archive has more than one x32/d3d9.dll" }
    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    & $Tar -xzf $Archive -C $Dest $hits[0]
    if ($LASTEXITCODE -ne 0) { throw "could not extract x32/d3d9.dll" }
    $file = Join-Path $Dest ($hits[0] -replace '^\./', '')
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "x32/d3d9.dll was not extracted" }
    return $file
}

function Get-PinnedArchive([string]$OutFile) {
    Add-Type -AssemblyName System.Net.Http
    $handler = New-Object System.Net.Http.HttpClientHandler
    $handler.AllowAutoRedirect = $false
    $client = New-Object System.Net.Http.HttpClient($handler)
    $client.Timeout = [TimeSpan]::FromMinutes(5)
    $client.DefaultRequestHeaders.UserAgent.ParseAdd("RynthCore-Fetch-Dxvk/2.0")
    try {
        $uri = [Uri]$PinUrl
        Assert-AllowedUri $uri $true
        for ($hop = 0; $hop -le 5; $hop++) {
            $resp = $client.GetAsync($uri, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
            $code = [int]$resp.StatusCode
            if ($code -in 301, 302, 303, 307, 308) {
                $loc = $resp.Headers.Location
                if (-not $loc) { throw "redirect without a location" }
                $uri = if ($loc.IsAbsoluteUri) { $loc } else { New-Object Uri($uri, $loc) }
                Assert-AllowedUri $uri $false
                $resp.Dispose()
                continue
            }
            if (-not $resp.IsSuccessStatusCode) { throw "server answered $code $($resp.ReasonPhrase)" }
            $len = $resp.Content.Headers.ContentLength
            if ($len -and $len -gt $MaxBytes) { throw "download claims $len bytes (limit $MaxBytes)" }
            $in = $resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
            $out = [IO.File]::Create($OutFile)
            try {
                $buf = New-Object byte[] 81920
                $total = 0L
                while (($n = $in.Read($buf, 0, $buf.Length)) -gt 0) {
                    $total += $n
                    if ($total -gt $MaxBytes) { throw "download is larger than the $MaxBytes byte limit" }
                    $out.Write($buf, 0, $n)
                }
            } finally { $out.Dispose(); $in.Dispose(); $resp.Dispose() }
            return
        }
        throw "too many redirects"
    } finally { $client.Dispose() }
}

# Run the download only when the script is executed, not when its functions are dot-sourced.
if ($MyInvocation.InvocationName -ne ".") {
    if ([string]::IsNullOrWhiteSpace($Target)) {
        $core = $env:RYNTHCORE_DIR
        if ([string]::IsNullOrWhiteSpace($core)) { $core = "C:\Games\RynthCore" }
        $Target = Join-Path $core "Runtime\dxvk"
    }

    $stage = Join-Path $env:TEMP ("rynthcore-dxvk-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    try {
        $tarball = Join-Path $stage "dxvk-archive.tar.gz"
        Write-Host "Downloading DXVK $PinVersion from $PinUrl ..."
        Get-PinnedArchive $tarball

        Write-Host "Verifying size and SHA-256 ..."
        Assert-ArchiveMatchesPin $tarball $PinSize $PinSha256

        $dll = Expand-DxvkD3d9 $tarball (Join-Path $stage "extract")
        $dllHash = (Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash.ToLowerInvariant()

        New-Item -ItemType Directory -Force -Path $Target | Out-Null
        $manifest = Join-Path $Target "manifest.json"
        if (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest -Force }   # no manifest = cache invalid until complete
        Copy-Item -LiteralPath $dll -Destination (Join-Path $Target "d3d9.dll") -Force
        $utf8 = New-Object System.Text.UTF8Encoding $false
        $json = [ordered]@{
            Version       = $PinVersion
            ArchiveSha256 = $PinSha256
            ArchiveSize   = $PinSize
            DllSha256     = $dllHash
            DllSize       = (Get-Item -LiteralPath $dll).Length
            FetchedUtc    = (Get-Date).ToUniversalTime().ToString("o")
        } | ConvertTo-Json
        [IO.File]::WriteAllText($manifest, $json, $utf8)

        Write-Host "DXVK $PinVersion (hash verified) staged at $Target"
    } catch {
        Write-Host "DXVK download REJECTED: $($_.Exception.Message). Nothing was installed." -ForegroundColor Red
        exit 1
    } finally {
        Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
