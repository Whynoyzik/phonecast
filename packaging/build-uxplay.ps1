param([string]$UcrtDirectory = 'C:\msys64\ucrt64')

$ErrorActionPreference = 'Stop'
$ucrt = (Resolve-Path -LiteralPath $UcrtDirectory).Path
$tools = Join-Path $ucrt 'bin'
$cmake = Join-Path $tools 'cmake.exe'
$source = Join-Path (Split-Path -Parent $PSScriptRoot) 'third_party\uxplay'
$output = Join-Path $source 'build-phonecast'
$sourcePrefixMap = '-ffile-prefix-map="' + $source.Replace('\', '/') + '"=/_/uxplay'
$previousPath = $env:PATH
$configure = @(
    '-S', $source, '-B', $output, '-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release', '-DNO_MARCH_NATIVE=ON',
    "-DCMAKE_PREFIX_PATH=$ucrt", "-DCMAKE_MAKE_PROGRAM=$tools/ninja.exe",
    "-DCMAKE_C_COMPILER=$tools/gcc.exe", "-DCMAKE_CXX_COMPILER=$tools/g++.exe",
    "-DCMAKE_C_FLAGS=$sourcePrefixMap", "-DCMAKE_CXX_FLAGS=$sourcePrefixMap"
)
try {
    $env:PATH = "$tools;$previousPath"
    & $cmake @configure
    if ($LASTEXITCODE -ne 0) { throw 'UxPlay configuration failed.' }
    & $cmake --build $output --parallel 4
    if ($LASTEXITCODE -ne 0) { throw 'UxPlay build failed.' }
} finally {
    $env:PATH = $previousPath
}
