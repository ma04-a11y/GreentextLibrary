# Builds installer\Output\GreentextLibrary-Setup-<version>.exe
#   powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1
# Needs the .NET 9 SDK and Inno Setup 6 (https://jrsoftware.org/isinfo.php). People installing the app need neither.
$ErrorActionPreference = "Stop"
$here = $PSScriptRoot
$project = Split-Path $here -Parent

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 isn't installed. Get it from https://jrsoftware.org/isinfo.php" }

$version = ([xml](Get-Content "$project\GreentextLibrary.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { $version = "1.0.0" }
Write-Host "Greentext Library $version" -ForegroundColor Green

# Same trimmed standalone build as the Standalone profile, but not compressed inside the exe:
# the installer's LZMA compression shrinks it further, and the installed app starts a little faster.
$appDir = "$here\build\app"
if (Test-Path $appDir) { Remove-Item $appDir -Recurse -Force }
dotnet publish "$project\GreentextLibrary.csproj" -p:PublishProfile=Standalone -p:EnableCompressionInSingleFile=false "-p:PublishDir=$appDir\"
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

& $iscc /Q "/DAppVersion=$version" "$here\GreentextLibrary.iss"
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed" }

$setup = Get-Item "$here\Output\GreentextLibrary-Setup-$version.exe"
Write-Host ("Done: {0}  ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green
