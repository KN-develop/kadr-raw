$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:KADR_TEST_RUNNER -ne 'github-hosted' -or
    $env:RUNNER_OS -ne 'Windows' -or ![Environment]::Is64BitProcess) {
  throw 'Run this test only on a disposable GitHub-hosted Windows x64 runner.'
}

$folder = Join-Path $env:ProgramFiles 'Kadr RAW'
$shortcut = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Kadr RAW.lnk'
$key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\KadrRAW_is1'
$registration = "HKLM:\$key"
$uninstaller = Join-Path $folder 'unins000.exe'
$silent = '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'

foreach ($path in $folder, $shortcut, $registration, "HKCU:\$key") {
  if (Test-Path -LiteralPath $path) { throw "Existing installation found at $path" }
}

# Leave the destination and install mode at their defaults.
$setup = Start-Process -FilePath '.\dist\KadrRAW-Setup-x64.exe' -ArgumentList ($silent + '/SP-') -WindowStyle Hidden -Wait -PassThru
if ($setup.ExitCode -ne 0) { throw "Installation failed ($($setup.ExitCode))" }
foreach ($file in "$folder\KadrRAW.exe", "$folder\KadrRAW.installed.ini", $uninstaller, $shortcut) {
  if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing installed file: $file" }
}
if (!(Test-Path -LiteralPath $registration)) { throw "Missing registration: $registration" }

$removal = Start-Process -FilePath $uninstaller -ArgumentList $silent -WindowStyle Hidden -Wait -PassThru
if ($removal.ExitCode -ne 0) { throw "Uninstall failed ($($removal.ExitCode))" }
foreach ($path in $folder, $shortcut, $registration) {
  if (Test-Path -LiteralPath $path) { throw "Uninstall left behind $path" }
}
Write-Output "OK  Default install and uninstall in $folder"
