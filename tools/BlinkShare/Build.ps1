[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BlinkCheckout,
    [Parameter(Mandatory)][string]$Cloudflared,
    [Parameter(Mandatory)][string]$PublishDirectory
)
$ErrorActionPreference = 'Stop'
# Update these pins only after reviewing the upstream source and dependency notices.
$commit = 'baed5cd56b9b5d6a10923586520b67b615c2316b'
$relaySha256 = '555B46C85582461D189CAC30D14AD05480D612613801BE9F110B8CE08C5B2113'
if ((Get-FileHash -LiteralPath $Cloudflared -Algorithm SHA256).Hash -ne $relaySha256) {
    throw 'Wrong cloudflared hash; use the reviewed Blink 9.1.5 release asset.'
}
$PublishDirectory = (Resolve-Path -LiteralPath $PublishDirectory).Path
$out = Join-Path $PublishDirectory 'One.Blink'
if (Test-Path -LiteralPath $out) { throw 'Use a fresh publish directory to avoid mixing module versions.' }
$staging = Join-Path $PublishDirectory ('.blink-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
$coreFiles = @('Session.cs','LocalHttp.cs','Link.cs','Bundle.cs','Transfers.cs','TransferReader.cs')
$assets = @('page.html','ui.js','dagger.png')
$gitFiles = @($coreFiles + $assets | ForEach-Object { "source/$_" }) + @('Cloudflare-LICENSE.txt', 'lhr_hosts', 'source/Extras.cs')
$archive = Join-Path $staging 'source.zip'
& git -C $BlinkCheckout archive --format=zip "--output=$archive" $commit -- @gitFiles
if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the pinned Blink source tree.' }
Expand-Archive -LiteralPath $archive -DestinationPath $staging
$module = Join-Path $staging 'One.Blink'
New-Item -ItemType Directory -Path $module | Out-Null
$payload = Join-Path $module 'One.Blink.Worker.exe'
$source = Join-Path $staging 'source'
# Copy only the pinned byte-range stream, not desktop UI, external age tools or image decoders.
$extra = [IO.File]::ReadAllText((Join-Path $source 'Extras.cs'))
$at = $extra.IndexOf('internal sealed class RangeSink:Stream{', [StringComparison]::Ordinal)
if ($at -lt 0) { throw 'Expected RangeSink not found in pinned source.' }
[IO.File]::WriteAllText((Join-Path $source 'RangeSink.cs'), 'using System; using System.IO; ' + $extra.Substring($at))
$sessionPath = Join-Path $source 'Session.cs'
$session = [IO.File]::ReadAllText($sessionPath)
$before = 'byte[] bytes=Extras.Thumbnail(sources[i].Name);r.ContentType="image/jpeg";r.ContentLength64=bytes.Length;if(q.HttpMethod!="HEAD")r.OutputStream.Write(bytes,0,bytes.Length);r.Close();'
if (!$session.Contains($before)) { throw 'Expected thumbnail route not found in pinned source.' }
$session = $session.Replace($before, 'Reply(c,404,"");')
$privateConstructor = 'private Session(string[] files,bool receive,DateTime expires,bool listen)'
if (!$session.Contains($privateConstructor)) { throw 'Expected session constructor not found in pinned source.' }
# One owns the link lifetime; it stops on explicit cancellation or pipe EOF.
$session = $session.Replace($privateConstructor, 'internal Session(string[] files,bool receive,DateTime expires,bool listen)')

$session = [regex]::Replace($session, 'string thumb=\(item\.Length[^\r\n]+?:"";', 'string thumb="";')
if ($session.Contains('src=''thumb/')) { throw 'Expected thumbnail markup not removed.' }
[IO.File]::WriteAllText($sessionPath, $session, [Text.UTF8Encoding]::new($false))
$linkPath = Join-Path $source 'Link.cs'
$link = [IO.File]::ReadAllText($linkPath)
$before = 'UserKnownHostsFile=lhr_hosts -o StrictHostKeyChecking=yes'
if (!$link.Contains($before)) { throw 'Expected SSH host pin options not found.' }
$link = $link.Replace($before, 'UserKnownHostsFile=lhr_hosts -o GlobalKnownHostsFile=NUL -o StrictHostKeyChecking=yes')
[IO.File]::WriteAllText($linkPath, $link, [Text.UTF8Encoding]::new($false))
$keyCheck = & (Join-Path $env:WINDIR 'System32\OpenSSH\ssh-keygen.exe') -lf (Join-Path $staging 'lhr_hosts')
if ($LASTEXITCODE -ne 0 -or $keyCheck -notmatch [regex]::Escape('SHA256:pG6qrBxubYfWa1Zadu/V0NUgjEDiBds/7e2xzte/QNM')) { throw 'Unexpected localhost.run host key.' }
Copy-Item -LiteralPath (Join-Path $staging 'lhr_hosts') -Destination $module
$coreFiles += 'RangeSink.cs'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
$flags = @('/nologo','/optimize+','/platform:x64','/target:exe','/codepage:65001',"/out:$payload")
$flags += @('System.ServiceModel.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll' | ForEach-Object { '/r:' + $_ })
$flags += @($assets | ForEach-Object { '/resource:' + (Join-Path $source $_) + ',' + $_ })
$flags += @($coreFiles | ForEach-Object { Join-Path $source $_ })
$flags += (Join-Path $PSScriptRoot 'Worker.cs')
& $csc @flags
if ($LASTEXITCODE -ne 0) { throw 'Blink worker compilation failed.' }
Copy-Item -LiteralPath $Cloudflared -Destination (Join-Path $module 'cloudflared.exe')
Copy-Item -LiteralPath (Join-Path $staging 'Cloudflare-LICENSE.txt') -Destination $module
$manifest = @('One.Blink.Worker.exe', 'cloudflared.exe', 'lhr_hosts' | ForEach-Object {
    (Get-FileHash -LiteralPath (Join-Path $module $_) -Algorithm SHA256).Hash + '  ' + $_
})
[IO.File]::WriteAllLines((Join-Path $module 'sha256.txt'), $manifest, [Text.UTF8Encoding]::new($false))
Move-Item -LiteralPath $module -Destination $out
# Strictly limit cleanup to the freshly created, named staging directory.
$resolved = (Resolve-Path -LiteralPath $staging).Path
$parent = [IO.Path]::GetDirectoryName($resolved)
if ($parent -eq $PublishDirectory -and [IO.Path]::GetFileName($resolved) -match '^\.blink-build-[a-f0-9]{32}$') {
    Remove-Item -LiteralPath $resolved -Recurse -Force
}

