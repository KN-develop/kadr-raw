param(
  [switch]$Test,
  [switch]$Package,
  [switch]$Install,
  [string]$InstallDir = (Join-Path $PSScriptRoot '..\app'),
  [switch]$Installer,
  [string]$IsccPath
)
$ErrorActionPreference = 'Stop'
if ($Install) {
  # Resolve an explicit relative path before changing the working directory.
  $InstallDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallDir)
}
if ($Installer -and $IsccPath) {
  $IsccPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($IsccPath)
}

function Find-KadrIscc {
  $command = Get-Command 'ISCC.exe' -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($command) { return $command.Path }

  $local = Join-Path $PSScriptRoot '..\.local\tools\InnoSetup\ISCC.exe'
  if (Test-Path -LiteralPath $local -PathType Leaf) { return $local }
  $roots = @($env:ProgramW6432, $env:ProgramFiles, ${env:ProgramFiles(x86)})
  if ($env:LOCALAPPDATA) { $roots += Join-Path $env:LOCALAPPDATA 'Programs' }
  foreach ($version in 7, 6) {
    foreach ($root in $roots) {
      if (!$root) { continue }
      $path = Join-Path $root "Inno Setup $version\ISCC.exe"
      if (Test-Path -LiteralPath $path -PathType Leaf) { return $path }
    }
  }
  throw 'Inno Setup 7 or 6 was not found. Use -IsccPath to specify the location of ISCC.exe.'
}

function Get-KadrSources([string]$Folder) {
  Get-ChildItem -LiteralPath $Folder -File -Filter '*.cs' -Recurse |
    Sort-Object FullName |
    ForEach-Object { $_.FullName.Substring($PSScriptRoot.Length + 1) }
}

function New-KadrPackage([string]$Name, [string[]]$Files, [switch]$Flat) {
  $temp = Join-Path $build ([IO.Path]::GetRandomFileName())
  $zip = [IO.Compression.ZipFile]::Open($temp, 'Create')
  try {
    foreach ($file in $Files) {
      $path = Join-Path $PSScriptRoot $file
      $entry = if ($Flat) { [IO.Path]::GetFileName($file) } else { $file.Replace('\', '/') }
      [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $path, $entry) | Out-Null
    }
  } finally { $zip.Dispose() }
  Move-Item -LiteralPath $temp -Destination (Join-Path $dist $Name) -Force
  Write-Output "OK  dist\$Name"
}

Push-Location -LiteralPath $PSScriptRoot
try {
  $framework = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
  $csc = Join-Path $framework 'csc.exe'
  $build = Join-Path $PSScriptRoot 'build'
  New-Item -ItemType Directory -Force -Path $build | Out-Null
  $flags = @('/nologo','/codepage:65001','/langversion:5','/optimize+','/platform:x64',"/lib:$framework\WPF",
    '/reference:System.Net.Http.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll',
    '/reference:PresentationCore.dll,WindowsBase.dll,PresentationFramework.dll,System.Xaml.dll,System.Web.Extensions.dll,System.Xml.Linq.dll,System.Windows.Forms.dll,System.Drawing.dll',
    '/resource:src\Shell.xaml,Shell.xaml','/resource:LICENSE.txt,LICENSE.txt','/resource:src\Languages\en.json,Languages.en.json')
  $rotationCursors = @('Rotate.cur','Rotate45.cur','Rotate90.cur','Rotate135.cur','Rotate180.cur','Rotate225.cur','Rotate270.cur','Rotate315.cur')
  foreach ($name in $rotationCursors) { $flags += "/resource:src\Crop\$name,$name" }
  if (Test-Path -LiteralPath 'src\Kadr.ico') { $flags += '/win32icon:src\Kadr.ico' }
  $code = @(Get-KadrSources 'src')
  & $csc @flags /target:winexe /win32manifest:src\app.manifest /main:RawDesk.Shell /out:build\KadrRAW.exe @code
  if ($LASTEXITCODE -ne 0) { throw 'Application build failed' }
  Write-Output 'OK  build\KadrRAW.exe'

  if ($Test -or $Package) { $cases = @(Get-KadrSources 'tests') }
  if ($Test) {
    & $csc @flags /target:exe /main:RawDesk.TestSuite /out:build\Tests.exe @code @cases
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
    & '.\build\Tests.exe'
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
  }

  # Packaging and installation share the same allowlist. Never copy a data directory.
  $docs = @('README.md', 'README.en.md', 'LICENSE.txt')
  $appFiles = @('build\KadrRAW.exe') + $docs
  if ($Package -or $Installer) {
    $dist = Join-Path $PSScriptRoot 'dist'
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
  }
  if ($Package) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $sources = @('build.ps1', '.gitignore', 'installer\KadrRAW.iss', 'src\Shell.xaml', 'src\app.manifest', 'src\Languages\en.json')
    foreach ($name in $rotationCursors) { $sources += "src\Crop\$name" }
    if (Test-Path -LiteralPath 'src\Kadr.ico') { $sources += 'src\Kadr.ico' }
    New-KadrPackage 'KadrRAW-Windows-x64.zip' $appFiles -Flat
    New-KadrPackage 'KadrRAW-Source.zip' ($docs + $sources + $code + $cases)
  }
  if ($Installer) {
    if (!$IsccPath) { $IsccPath = Find-KadrIscc }
    if (!(Test-Path -LiteralPath $IsccPath -PathType Leaf)) { throw "ISCC.exe not found at $IsccPath" }
    & $IsccPath 'installer\KadrRAW.iss'
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed' }
    if (!(Test-Path -LiteralPath 'dist\KadrRAW-Setup-x64.exe' -PathType Leaf)) {
      throw 'Expected installer dist\KadrRAW-Setup-x64.exe was not created'
    }
    Write-Output 'OK  dist\KadrRAW-Setup-x64.exe'
  }
  if ($Install) {
    [IO.Directory]::CreateDirectory($InstallDir) | Out-Null
    foreach ($file in $appFiles) {
      $target = Join-Path $InstallDir ([IO.Path]::GetFileName($file))
      [IO.File]::Copy((Join-Path $PSScriptRoot $file), $target, $true)
    }
    Write-Output "OK  $InstallDir"
  }
} finally { Pop-Location }
