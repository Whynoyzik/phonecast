param(
    [ValidateSet('full', 'ios')]
    [string]$Variant = 'full',
    [switch]$Test,
    [switch]$FrameworkDependent,
    [switch]$NoRestore,
    [string]$RequestedVersion,
    [string]$UcrtDirectory = 'C:\msys64\ucrt64'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$ucrt = (Resolve-Path -LiteralPath $UcrtDirectory).Path
$ucrtBin = Join-Path $ucrt 'bin'
$objdump = Join-Path $ucrtBin 'objdump.exe'
$project = [xml](Get-Content -Raw -LiteralPath (Join-Path $root 'PhoneCast.csproj'))
$version = @($project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'PhoneCast.csproj must contain a numeric version.' }
if ($RequestedVersion -and $RequestedVersion -ne $version) { throw "Requested version differs from $version in PhoneCast.csproj." }

$archiveName = "PhoneCast-$version"
if ($Test) { $archiveName += '-test' }
if ($Variant -eq 'ios') { $archiveName += '-iOS' }
if ($FrameworkDependent) { $archiveName += '-light' }
$archiveName += '.zip'
$dist = Join-Path $root 'dist'
$destination = Join-Path $dist $archiveName
if (Test-Path -LiteralPath $destination) { throw "Archive already exists: $destination" }

$stageRoot = Join-Path $root 'obj\packaging'
[void][IO.Directory]::CreateDirectory($stageRoot)
$stageRoot = (Resolve-Path -LiteralPath $stageRoot).Path
$workspace = (Resolve-Path -LiteralPath $root).Path
if (-not $stageRoot.StartsWith($workspace + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Packaging directory must be inside the repository.'
}
$stage = Join-Path $stageRoot ([guid]::NewGuid().ToString('N'))
$payload = Join-Path $stage 'PhoneCast'
$runtime = Join-Path $payload 'runtime'
$runtimeBin = Join-Path $runtime 'bin'
$runtimePlugins = Join-Path $runtime 'lib\gstreamer-1.0'
$runtimeScanner = Join-Path $runtime 'libexec\gstreamer-1.0'
$licenses = Join-Path $payload 'licenses'
$archive = Join-Path $stage $archiveName

$importsByFile = @{}
$systemDirectory = [Environment]::GetFolderPath('System')
function Get-UcrtDependencies([string[]]$Binaries) {
    $visited = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $queue = [Collections.Generic.Queue[string]]::new()
    foreach ($binary in $Binaries) { $queue.Enqueue($binary) }
    while ($queue.Count -gt 0) {
        $binary = $queue.Dequeue()
        if (-not $visited.Add($binary)) { continue }
        if (-not $importsByFile.ContainsKey($binary)) {
            $details = & $objdump -p $binary
            if ($LASTEXITCODE -ne 0) { throw "Cannot inspect Windows imports: $binary" }
            $importsByFile[$binary] = @(foreach ($line in $details) {
                if ($line -match '^\s*DLL Name:\s+([^\\/:]+?)\s*$') { $Matches[1] }
            })
        }
        foreach ($import in $importsByFile[$binary]) {
            $dependency = Join-Path $ucrtBin $import
            if (Test-Path -LiteralPath $dependency -PathType Leaf) {
                $queue.Enqueue($dependency)
            } elseif ($import -notmatch '^(api|ext)-ms-' -and
                -not (Test-Path -LiteralPath (Join-Path $systemDirectory $import) -PathType Leaf)) {
                throw "Missing dependency $import (imported by $(Split-Path -Leaf $binary))."
            }
        }
    }
    foreach ($binary in $visited) {
        if ($binary.StartsWith($ucrtBin + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -and
            [IO.Path]::GetExtension($binary) -eq '.dll') { $binary }
    }
}

function Copy-OptionalLicense([string]$Source, [string]$Name) {
    if (Test-Path -LiteralPath $Source -PathType Leaf) {
        Copy-Item -LiteralPath $Source -Destination (Join-Path $licenses $Name)
    } else { Write-Warning "License text missing: $Source" }
}

try {
    foreach ($directory in @($runtimeBin, $runtimePlugins, $runtimeScanner, $licenses)) {
        [void][IO.Directory]::CreateDirectory($directory)
    }

    $plugins = @(
        'app', 'coreelements', 'typefindfunctions', 'playback', 'videoparsersbad', 'audioparsers', 'pbtypes',
        'd3d11', 'd3d12', 'libav', 'videoconvertscale', 'audioconvert', 'audioresample', 'volume', 'level',
        'autodetect', 'wasapi2', 'wasapi', 'directsound'
    )
    $pluginPaths = @(foreach ($plugin in $plugins) { Join-Path $ucrt "lib\gstreamer-1.0\libgst$plugin.dll" })
    & (Join-Path $PSScriptRoot 'build-uxplay.ps1') -UcrtDirectory $ucrt
    $receiver = Join-Path $root 'third_party\uxplay\build-phonecast\uxplay.exe'
    $scanner = Join-Path $ucrt 'libexec\gstreamer-1.0\gst-plugin-scanner.exe'
    Copy-Item -LiteralPath $receiver -Destination $runtimeBin
    Copy-Item -LiteralPath $scanner -Destination $runtimeScanner
    Copy-Item -LiteralPath $pluginPaths -Destination $runtimePlugins
    foreach ($dll in Get-UcrtDependencies (@($receiver, $scanner) + $pluginPaths)) {
        Copy-Item -LiteralPath $dll -Destination $runtimeBin
    }
    foreach ($dll in Get-UcrtDependencies @($scanner)) { Copy-Item -LiteralPath $dll -Destination $runtimeScanner }

    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'user-guide.txt') -Destination (Join-Path $payload 'Инструкция.txt')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'licenses.txt') -Destination (Join-Path $licenses 'ЛИЦЕНЗИИ.txt')
    Copy-Item -LiteralPath (Join-Path $root 'uxplay\phonecast.patch') -Destination (Join-Path $licenses 'uxplay-phonecast.patch')
    Copy-Item -LiteralPath (Join-Path $root 'third_party\uxplay\LICENSE') -Destination (Join-Path $licenses 'UxPlay-GPL-3.0.txt')
    Copy-OptionalLicense (Join-Path $ucrt 'share\licenses\glib2\COPYING') 'LGPL-2.1.txt'
    Copy-OptionalLicense (Join-Path $ucrt 'share\licenses\openssl\LICENSE') 'OpenSSL-Apache-2.0.txt'
    Copy-OptionalLicense (Join-Path $ucrt 'share\licenses\whisper.cpp\LICENSE') 'whisper.cpp-MIT.txt'
    if (Test-Path -LiteralPath (Join-Path $runtimeBin 'vulkan-1.dll')) {
        Copy-OptionalLicense (Join-Path $ucrt 'share\licenses\vulkan-loader\LICENSE') 'Vulkan-Loader-LICENSE.txt'
    }

    if ($Variant -eq 'full') {
        $candidates = foreach ($directory in Get-ChildItem -LiteralPath (Join-Path $root 'third_party\scrcpy') -Directory) {
            if ($directory.Name -match '^scrcpy-win64-v(\d+\.\d+(?:\.\d+)?)$') {
                [pscustomobject]@{ Folder = $directory.FullName; Version = [version]$Matches[1] }
            }
        }
        $scrcpy = $candidates | Sort-Object Version -Descending | Select-Object -First 1
        if (-not $scrcpy) { throw 'Place scrcpy-win64-vX.Y.Z under third_party\scrcpy.' }
        $scrcpyOut = Join-Path $runtime 'scrcpy'
        [void][IO.Directory]::CreateDirectory($scrcpyOut)
        foreach ($file in @('adb.exe', 'scrcpy.exe', 'scrcpy-server', 'LICENSE.txt')) {
            Copy-Item -LiteralPath (Join-Path $scrcpy.Folder $file) -Destination $scrcpyOut
        }
        Get-ChildItem -LiteralPath $scrcpy.Folder -File |
            Where-Object Extension -in @('.dll', '.png') |
            ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $scrcpyOut }
        Set-Content -LiteralPath (Join-Path $scrcpyOut 'version.txt') -Value $scrcpy.Version.ToString() -Encoding ascii
        Copy-Item -LiteralPath (Join-Path $scrcpy.Folder 'LICENSE.txt') -Destination (Join-Path $licenses 'scrcpy-Apache-2.0.txt')
        Copy-OptionalLicense (Join-Path $ucrt 'share\licenses\SDL3\LICENSE.txt') 'SDL-zlib.txt'
    }

    $mode = if ($Variant -eq 'ios') { if ($Test) { 'ios-test' } else { 'ios' } } elseif ($Test) { 'test' } else { 'release' }
    $published = Join-Path $stage 'publish'
    & (Join-Path $PSScriptRoot 'build-app.ps1') -Mode $mode -OutputDirectory $published -NoRestore:$NoRestore -FrameworkDependent:$FrameworkDependent
    Get-ChildItem -LiteralPath $published -File |
        Where-Object { $_.Extension -in @('.exe', '.dll') -or $_.Name -eq 'uxplayrc' } |
        ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $payload }
    $app = Get-Item -LiteralPath (Join-Path $payload 'PhoneCast.exe')
    if ($app.VersionInfo.FileVersion -ne "$version.0") { throw 'Packaged executable version does not match the project.' }

    if (-not $FrameworkDependent) {
        $dotnet = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue
        $sdkRoot = if ($dotnet) { Split-Path -Parent $dotnet.Source } else { Join-Path $root '..\.dotnet' }
        Copy-OptionalLicense (Join-Path $sdkRoot 'LICENSE.txt') 'dotnet-MIT.txt'
        Copy-OptionalLicense (Join-Path $sdkRoot 'ThirdPartyNotices.txt') 'dotnet-ThirdPartyNotices.txt'
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
    [void][IO.Directory]::CreateDirectory($dist)
    [IO.File]::Move($archive, $destination)
    $package = Get-Item -LiteralPath $destination
    Write-Output ("{0} ({1:N1} MiB)" -f $package.FullName, ($package.Length / 1MB))
    Write-Output ("SHA-256: " + (Get-FileHash -LiteralPath $destination).Hash)
} finally {
    if (Test-Path -LiteralPath $stage) {
        $resolvedStage = (Resolve-Path -LiteralPath $stage).Path
        if ((Split-Path -Parent $resolvedStage) -eq $stageRoot -and
            -not ((Get-Item -LiteralPath $stage).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolvedStage -Recurse -Force
        }
    }
}
