param(
    [ValidateSet('release', 'test', 'ios', 'ios-test', 'ios-usb-dev')]
    [string]$Mode = 'test',
    [string]$OutputDirectory,
    [switch]$FrameworkDependent,
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
if ($Mode -eq 'ios-usb-dev' -and !$OutputDirectory) { $OutputDirectory = Join-Path $projectRoot 'build\ios-usb-dev' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $projectRoot 'build' }
$outputPath = [IO.Path]::GetFullPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($outputPath)
$outputPath = (Resolve-Path -LiteralPath $outputPath).Path
$stagingParent = if ($outputPath -eq (Join-Path $projectRoot 'build')) {
    Join-Path $projectRoot 'obj\build-app'
} else { $outputPath }
[void][IO.Directory]::CreateDirectory($stagingParent)
$stagingParent = (Resolve-Path -LiteralPath $stagingParent).Path
$staging = Join-Path $stagingParent ('.publish-' + [guid]::NewGuid().ToString('N'))
$dotnetCommand = Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue
$dotnet = if ($dotnetCommand) { $dotnetCommand.Source } else { Join-Path $projectRoot '..\.dotnet\dotnet.exe' }
if (-not (Test-Path -LiteralPath $dotnet -PathType Leaf)) { throw '.NET 8 SDK not found. See global.json.' }

$publish = @(
    'publish', (Join-Path $projectRoot 'PhoneCast.csproj'), '-c', 'Release', '-r', 'win-x64',
    '--self-contained', (-not $FrameworkDependent).ToString().ToLowerInvariant(), '-o', $staging
)
if ($Mode -in @('test', 'ios-test')) { $publish += '-p:PhoneCastTestBuild=true' }
if ($Mode -in @('ios', 'ios-test')) { $publish += '-p:PhoneCastIosOnly=true' }
if ($Mode -eq 'ios-usb-dev') { $publish += '-p:PhoneCastIosUsbDev=true' }
if ($NoRestore) { $publish += '--no-restore' }

Push-Location -LiteralPath $projectRoot
try {
    & $dotnet @publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }
    Copy-Item -LiteralPath (Join-Path $projectRoot 'uxplay\uxplayrc') -Destination $staging -Force
    $files = Get-ChildItem -LiteralPath $staging -Recurse -File | Sort-Object { $_.Name -eq 'PhoneCast.exe' }
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($staging, $file.FullName)
        $target = Join-Path $outputPath $relative
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $target))
        if (Test-Path -LiteralPath $target) {
            # Публикация напрямую не может перезаписать exe, когда Windows удерживает его для чтения.
            $backup = Join-Path $staging ('.previous-' + [guid]::NewGuid().ToString('N'))
            [IO.File]::Replace($file.FullName, $target, $backup)
        } else { [IO.File]::Move($file.FullName, $target) }
    }
} finally {
    Pop-Location
    if (Test-Path -LiteralPath $staging) {
        $resolved = (Resolve-Path -LiteralPath $staging).Path
        if ((Split-Path -Parent $resolved) -eq $stagingParent -and
            -not ((Get-Item -LiteralPath $staging).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            try { Remove-Item -LiteralPath $resolved -Recurse -Force }
            catch { Write-Warning "Temporary build directory is in use: $resolved" }
        }
    }
}
