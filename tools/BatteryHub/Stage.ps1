param(
    [Parameter(Mandatory)][string]$Cache,
    [Parameter(Mandatory)][string]$PublishRoot
)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath($PublishRoot)
if (!(Test-Path -LiteralPath $root -PathType Container)) { throw 'Publish first; provide the One payload folder.' }
$cacheDir = [IO.Path]::GetFullPath($Cache)
New-Item -ItemType Directory -Force -Path $cacheDir | Out-Null
$repo = 'https://github.com/krisgfx9/Wireless-Device-Battery-Monitor'
$release = "$repo/releases/download/v1.1.4"
function Get-Pinned([string]$name,[string]$url,[string]$hash,[string]$algorithm='SHA256') {
    $cached = Join-Path $cacheDir $name
    if (!(Test-Path -LiteralPath $cached -PathType Leaf)) {
        $tmp = "$cached.$([Guid]::NewGuid().ToString('N')).download"
        try {
            & curl.exe -fLsS --max-time 120 --retry 1 $url -o $tmp
            if ($LASTEXITCODE -ne 0) { throw "Download failed: $name" }
            if ((Get-FileHash -LiteralPath $tmp -Algorithm $algorithm).Hash -ne $hash) { throw "Checksum mismatch: $name" }
            Move-Item -LiteralPath $tmp -Destination $cached
        } finally {
            if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force }
        }
    }
    if ((Get-FileHash -LiteralPath $cached -Algorithm $algorithm).Hash -ne $hash) { throw "Invalid cached file: $name" }
    return $cached
}
$portable = Get-Pinned 'BatteryHub-1.1.4-portable.zip' "$release/BatteryHub-1.1.4-portable.zip" '79BF48ADD45651FE11EAA38F097AEBA5CFE369388B57779682641BFCCD3E460C'
$source = Get-Pinned 'BatteryHub-v1.1.4-source.tar.gz' "$repo/archive/refs/tags/v1.1.4.tar.gz" '3CB18849160F3AE943F6F0CBCC9FDE2CFB8CE83DB82979B27F20A62300CC643D'
$headset = Get-Pinned 'headsetcontrol-4.3.0.tar.gz' "$release/headsetcontrol-4.3.0.tar.gz" '918DCACF8AEF347744B36B2D259D76880FA64B3869F0F8EF26B6576B873D28A7'
$hidapi = Get-Pinned 'hidapi-0.15.0.tar.gz' 'https://codeload.github.com/libusb/hidapi/tar.gz/refs/tags/hidapi-0.15.0' 'A4DDD13A80A84956872FA52AA861B40E4959F301D8D91AFE0FEAF9DBD87394561E1FDD20CBF8CF47200845F80A8DB8A934BC2E3025FE6F16435E37C17621E7B6' 'SHA512'

$hashes = [ordered]@{
    'BatteryHub.exe' = '78F0855B222BFC0732F78D28D1CEFC9A8FBB9BF7EFCBDF3BE52558A00F7000A2'
    'headsetcontrol.exe' = 'E371DA043710DDB8FC70AF77F2CCAD1CD03F8C6F49BA423E08764AD7A94A3C40'
    'LICENSE.txt' = '230184F60BAE2FEAF244F10A8BAC053C8FF33A183BCC365B4D8B876D2B7F4809'
    'THIRD_PARTY_NOTICES.txt' = '37B3332151F7DD42954718CC76BFEA79DC731041DD164EEA6A19D503A2DBBBA3'
}
$target = Join-Path $root 'BatteryHub'
if (Test-Path -LiteralPath $target) { throw 'Use a fresh publish folder to stage BatteryHub.' }
New-Item -ItemType Directory -Path $target | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($portable)
try {
    foreach ($name in $hashes.Keys) {
        $entry = $zip.GetEntry($name)
        if ($null -eq $entry -or $entry.Length -lt 1 -or $entry.Length -gt 4MB) { throw "Invalid ZIP entry: $name" }
        $targetFile = Join-Path $target $name
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$targetFile,$false)
        if ((Get-FileHash -LiteralPath $targetFile -Algorithm SHA256).Hash -ne $hashes[$name]) { throw "Bad component: $name" }
    }
} finally { $zip.Dispose() }

$sourceDir = Join-Path $target 'CorrespondingSource'
New-Item -ItemType Directory -Path $sourceDir | Out-Null
foreach ($archive in @($source,$headset,$hidapi)) {
    Copy-Item -LiteralPath $archive -Destination $sourceDir
}
$note = @'
Unmodified upstream BatteryHub v1.1.4 and HeadsetControl v4.3.0.
Exact source archives and their build scripts are included in this folder.
Upstream: https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.4
HeadsetControl Windows build: https://github.com/Sapd/HeadsetControl/blob/4.3.0/.github/workflows/build-artifacts.yml
It pins vcpkg 9e593bb18ea69cc5095e012465dcd675a822ed0d, HIDAPI 0.15.0#1 (vcpkg port recipe has no patches):
https://github.com/microsoft/vcpkg/tree/9e593bb18ea69cc5095e012465dcd675a822ed0d/ports/hidapi
HIDAPI source contains its original license texts. The upstream GPL license and notices are next to the executable files.
'@
[IO.File]::WriteAllText((Join-Path $sourceDir 'README.txt'), $note, [Text.UTF8Encoding]::new($false))
Get-ChildItem -LiteralPath $target -File -Recurse | ForEach-Object { Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256 }
