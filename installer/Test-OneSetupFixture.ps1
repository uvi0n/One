[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $Compiler,
    [switch] $RunInDisposableVm
)
$ErrorActionPreference = 'Stop'
# Compile-only on a normal workstation. Runtime QA is exclusively for a disposable VM
# logged in as OneInstallerQA, or for the standard Windows Sandbox test user.
if ($RunInDisposableVm -and $env:USERNAME -notin @('OneInstallerQA', 'WDAGUtilityAccount')) {
    throw 'Runtime QA requires the disposable OneInstallerQA VM user or Windows Sandbox. Use compile-only here.'
}

if ($RunInDisposableVm -and $env:USERNAME -eq 'OneInstallerQA') {
    $pc = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop
    if (("$($pc.Manufacturer) $($pc.Model)") -notmatch 'Virtual Machine|VMware|VirtualBox|QEMU|KVM|Parallels') {
        throw 'OneInstallerQA must be logged into a disposable Windows VM, not a physical workstation.'
    }
}

$compilerFile = (Resolve-Path -LiteralPath $Compiler).Path
if ([IO.Path]::GetFileName($compilerFile) -ne 'ISCC.exe') { throw 'Provide the verified Inno Setup ISCC.exe.' }
$scriptDir = (Resolve-Path -LiteralPath $PSScriptRoot).Path
$repo = Split-Path -Parent $scriptDir
$id = [guid]::NewGuid().ToString()
$tag = "uvi0n.One.SetupFixture.$id"
$work = Join-Path ([IO.Path]::GetTempPath()) "OneSetupFixture-$id"
$target = Join-Path $work 'install'
$data = Join-Path $work 'synthetic-user-settings.txt'
$payload = Join-Path $work 'payload'
$output = Join-Path $work 'output'
$iss = Join-Path $work 'Fixture.iss'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{' + $id + '}_is1'
if ($work.IndexOfAny([char[]]'{}"') -ge 0 -or $repo.IndexOfAny([char[]]'{}"') -ge 0) { throw 'Unsupported QA path.' }
New-Item -ItemType Directory -Path $work | Out-Null
New-Item -ItemType Directory -Path $payload,$output | Out-Null

$in = [IO.File]::ReadAllText((Join-Path $scriptDir 'DynamicIsland.iss'))
function Replace-Line([string] $needle, [string] $value) {
    $rx = [regex]::new($needle, [Text.RegularExpressions.RegexOptions]::Multiline)
    if ($rx.Matches($script:in).Count -ne 1) { throw "Setup fixture anchor changed: $needle" }
    $script:in = $rx.Replace($script:in, [Text.RegularExpressions.MatchEvaluator] { param($m) $value })
}
Replace-Line '^AppId=.*\r?$' ('AppId={{' + $id + '}')
Replace-Line '^AppName=.*\r?$' 'AppName=One disposable fixture'
Replace-Line '^AppVerName=.*\r?$' 'AppVerName=One disposable fixture {#AppVer}'
Replace-Line '^UninstallDisplayName=.*\r?$' 'UninstallDisplayName=One disposable fixture'
Replace-Line '^DefaultDirName=.*\r?$' ('DefaultDirName=' + $target)
Replace-Line '^SetupIconFile=.*\r?$' ('SetupIconFile=' + (Join-Path $repo 'Assets\icon.ico'))
Replace-Line '^WizardImageFile=.*\r?$' ('WizardImageFile=' + (Join-Path $scriptDir 'wizard.bmp'))
Replace-Line '^WizardSmallImageFile=.*\r?$' ('WizardSmallImageFile=' + (Join-Path $scriptDir 'wizard-small.bmp'))
Replace-Line '^LicenseFile=.*\r?$' ('LicenseFile=' + (Join-Path $repo 'LICENSE'))
$in = [regex]::Replace($in, '(?ms)^\[(Icons|Run)\].*?(?=^\[)', '')
$in = $in.Replace('ValueName: "uvi0n.One"',('ValueName: "' + $tag + '"'))
$in = $in.Replace("'uvi0n.One'","'$tag'").Replace('uvi0n.One.SingleInstance',"$tag.SingleInstance")
$in = $in.Replace('CloseApplications=yes','CloseApplications=no')
if ($in -match '(?m)^\[(Run|Icons|UninstallRun|InstallDelete|UninstallDelete)\]' -or
    $in -match '(?m)ValueName:\s*"uvi0n\.One"' -or
    $in -match 'DelTree\(' -or $in -match '034B325A-B53B-4855-8245-2904531A2BF6') {
    throw 'Fixture unexpectedly preserves a production operation.'
}
[IO.File]::WriteAllText($iss,$in,[Text.UTF8Encoding]::new($true))
foreach ($version in '1.0.0','1.0.1') {
    # Text by design. Even if attempted, it cannot execute as a Windows program.
    [IO.File]::WriteAllText((Join-Path $payload 'DynamicIsland.exe'),"Synthetic One $version")
    & $compilerFile /Qp "/DAppVer=$version" "/DAppNum=$version" "/DPublishRoot=$payload" "/DOutputRoot=$output" $iss
    if ($LASTEXITCODE -ne 0) { throw "Inno fixture compile failed: $version ($LASTEXITCODE)" }
}
"Compiled fixtures only: $output"
if (!$RunInDisposableVm) { return }

function Start-Fixture([string] $path, [string] $arguments) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing fixture: $path" }
    $p = Start-Process -FilePath $path -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($p.ExitCode -ne 0) { throw "Fixture process failed ($($p.ExitCode)): $path" }
}
function Assert-Payload([string] $version) {
    $path = Join-Path $target 'DynamicIsland.exe'
    if ([IO.File]::ReadAllText($path) -ne "Synthetic One $version") { throw "Wrong installed fixture version: $version" }
}
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath $uninstallKey) -or
    $null -ne (Get-ItemPropertyValue -LiteralPath $runKey -Name $tag -ErrorAction SilentlyContinue)) {
    throw 'Fixture identity is not clean.'
}
$argsBase = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /TASKS=autostart'
$log1 = Join-Path $work 'first-install.log'
$log2 = Join-Path $work 'upgrade.log'
$log3 = Join-Path $work 'uninstall.log'
Start-Fixture (Join-Path $output 'One-1.0.0-setup.exe') ($argsBase+' /LOG="'+$log1+'"')
Assert-Payload '1.0.0'
if ((Get-ItemPropertyValue -LiteralPath $runKey -Name $tag) -ne ('"'+(Join-Path $target 'DynamicIsland.exe')+'"')) {
    throw 'Isolated autostart entry not created.'
}
[IO.File]::WriteAllText($data,'settings preserved')
[IO.File]::WriteAllText((Join-Path $target 'untracked.txt'),'untracked file preserved')
Remove-ItemProperty -LiteralPath $runKey -Name $tag
Start-Fixture (Join-Path $output 'One-1.0.1-setup.exe') ($argsBase+' /LOG="'+$log2+'"')
Assert-Payload '1.0.1'
if ($null -ne (Get-ItemPropertyValue -LiteralPath $runKey -Name $tag -ErrorAction SilentlyContinue)) {
    throw 'Fixture upgrade re-enabled opted-out autostart.'
}
if (([IO.File]::ReadAllText($data) -ne 'settings preserved') -or
    ([IO.File]::ReadAllText((Join-Path $target 'untracked.txt')) -ne 'untracked file preserved')) { throw 'Fixture upgrade altered untouched files.' }
Start-Fixture (Join-Path $target 'unins000.exe') ('/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG="'+$log3+'"')
if ((Test-Path -LiteralPath (Join-Path $target 'DynamicIsland.exe')) -or
    (Test-Path -LiteralPath $uninstallKey) -or
    ([IO.File]::ReadAllText($data) -ne 'settings preserved') -or
    ([IO.File]::ReadAllText((Join-Path $target 'untracked.txt')) -ne 'untracked file preserved')) { throw 'Fixture uninstall did not honor package ownership boundaries.' }
"PASS: synthetic 1.0.0 → 1.0.1 setup upgrade and uninstall; logs: $work"
"Not tested: production binary launch, application profile migration, built-in updater and release channel."
