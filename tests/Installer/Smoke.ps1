$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:KADR_TEST_RUNNER -ne 'github-hosted' -or
    $env:RUNNER_OS -ne 'Windows' -or ![Environment]::Is64BitProcess) {
  throw 'Run this test only on a disposable GitHub-hosted Windows x64 runner.'
}

$key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\KadrRAW_is1'
$custom = Join-Path $env:LOCALAPPDATA "Kadr RAW upgrade $([Guid]::NewGuid())"
$machine = @{
  Folder = Join-Path $env:ProgramFiles 'Kadr RAW'
  Data = Join-Path $env:LOCALAPPDATA 'KadrRaw\data'
  Shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Kadr RAW.lnk'
  Registration = "HKLM:\$key"
  OldFlags = @()
}
$personal = @{
  Folder = $custom
  Data = Join-Path $custom 'data'
  Shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Kadr RAW.lnk'
  Registration = "HKCU:\$key"
  OldFlags = '/CURRENTUSER', ('/DIR="' + $custom + '"')
}
foreach ($copy in $machine, $personal) {
  foreach ($path in $copy.Folder, $copy.Data, $copy.Shortcut, $copy.Registration) {
    if (Test-Path -LiteralPath $path) { throw "Existing installation or data found at $path" }
  }
}

$setup = '.\dist\KadrRAW-Setup-x64.exe'
$version = [version](Get-Item .\build\KadrRAW.exe).VersionInfo.FileVersion
$hash = (Get-FileHash .\build\KadrRAW.exe).Hash
$previous = Join-Path $env:RUNNER_TEMP 'KadrRAW-Setup-0.8.1.exe'
$url = 'https://github.com/KN-develop/kadr-raw/releases/download/v0.8.1/KadrRAW-Setup-x64.exe'
Invoke-WebRequest $url -OutFile $previous -MaximumRetryCount 3
if ((Get-FileHash -LiteralPath $previous).Hash -ne '24fa7f675559651da4f1cc7e66097c7f2921fc64faaddde8b54669ba5c3d2f04') {
  throw 'Unexpected Kadr RAW 0.8.1 installer checksum'
}

$silent = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
function Install-KadrTestCopy($copy, $installer, [version]$expected, $flags = @()) {
  $result = Start-Process -FilePath $installer -ArgumentList ($silent + '/SP-' + $flags) -WindowStyle Hidden -Wait -PassThru
  if ($result.ExitCode -ne 0) { throw "Installation of $expected failed ($($result.ExitCode))" }

  $folder = $copy.Folder
  $exe = Join-Path $folder 'KadrRAW.exe'
  foreach ($file in $exe, "$folder\unins000.exe", $copy.Shortcut) {
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing installed file: $file" }
  }
  $registered = Get-ItemProperty -LiteralPath $copy.Registration
  if ($registered.InstallLocation.TrimEnd('\') -ne $folder -or $registered.DisplayVersion -ne $expected.ToString(3)) {
    throw "Wrong registered path or version for $folder"
  }
  $marker = Test-Path -LiteralPath "$folder\KadrRAW.installed.ini" -PathType Leaf
  if ($marker -ne ($folder -eq $machine.Folder)) { throw "Wrong installation mode in $folder" }
  if ([version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne $expected) { throw "Wrong version in $folder" }
  if ($installer -eq $setup -and (Get-FileHash -LiteralPath $exe).Hash -ne $hash) { throw "Stale executable in $folder" }
}

function Uninstall-KadrTestCopy($copy) {
  $folder = $copy.Folder
  $uninstaller = Join-Path $folder 'unins000.exe'
  $result = Start-Process -FilePath $uninstaller -ArgumentList $silent -WindowStyle Hidden -Wait -PassThru
  if ($result.ExitCode -ne 0) { throw "Uninstall failed ($($result.ExitCode))" }
  $paths = "$folder\KadrRAW.exe", $uninstaller, $machine.Folder, $machine.Shortcut, $personal.Shortcut,
           $machine.Registration, $personal.Registration
  foreach ($path in $paths) {
    if (Test-Path -LiteralPath $path) { throw "Uninstall left behind $path" }
  }
}

$fixtures = 'workspace.json', 'presets.json', 'labels\test.json'
function Assert-KadrTestData($data) {
  foreach ($file in $fixtures) {
    $path = Join-Path $data $file
    if ([IO.File]::ReadAllText($path) -cne $file) { throw "User data changed: $path" }
  }
}

Install-KadrTestCopy $machine $setup $version
Uninstall-KadrTestCopy $machine
Write-Output 'OK  Clean install and uninstall in Program Files'

foreach ($copy in $machine, $personal) {
  Install-KadrTestCopy $copy $previous '0.8.1.0' $copy.OldFlags
  New-Item -ItemType Directory -Path (Join-Path $copy.Data 'labels') | Out-Null
  foreach ($file in $fixtures) {
    [IO.File]::WriteAllText((Join-Path $copy.Data $file), $file)
  }

  # Neither the upgrade nor the repair gets a directory or install mode.
  foreach ($step in 'Upgrade', 'Repair') {
    Install-KadrTestCopy $copy $setup $version
    Assert-KadrTestData $copy.Data
    Write-Output "OK  $step in $($copy.Folder)"
  }
  Uninstall-KadrTestCopy $copy
  Assert-KadrTestData $copy.Data
  Write-Output "OK  Uninstall preserved $($copy.Data)"
}
