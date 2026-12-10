$ErrorActionPreference = 'Stop'

$version = 'v0.42.0'
$expectedHash = '8e5f77430efc53ef175804ba6618527e3af0448a0dcabf04d3cc72659d1a6fce'
$archiveName = "libmpv-$version-x86_64-w64-mingw32-lgpl.zip"
$directory = New-Item -ItemType Directory -Force (Join-Path $PSScriptRoot '../artifacts/libmpv')
$archive = Join-Path $directory.FullName $archiveName
$url = "https://github.com/mpv-player/mpv/releases/download/$version/$archiveName"

if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $expectedHash) {
    Invoke-WebRequest -Uri $url -OutFile $archive
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $expectedHash) {
    throw 'The downloaded libmpv archive failed SHA-256 verification.'
}
Expand-Archive -LiteralPath $archive -DestinationPath (Join-Path $directory.FullName $version) -Force
