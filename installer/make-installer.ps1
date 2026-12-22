# Builds the app with .NET included and makes the setup program in the dist folder. Nothing on this PC is installed or changed.
# -Name and -Id make a setup program that can be tested beside a copy that is in use.
param([string]$Name = 'StreamyDeckyDuck', [string]$Id, [string]$Output = (Join-Path $PSScriptRoot '..\dist'))
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot
$work = Join-Path $project 'obj\installer'
$toolVersion = '6.7.3'
$tool = Join-Path $PSScriptRoot "tools\inno-$toolVersion"

# Inno Setup, as a package that needs no installing. Its programs must be signed by its makers.
$compiler = Join-Path $tool 'tools\ISCC.exe'
if (-not (Test-Path $compiler)) {
    New-Item -ItemType Directory -Force $tool | Out-Null
    $package = Join-Path $tool 'package.zip'
    Invoke-WebRequest "https://api.nuget.org/v3-flatcontainer/tools.innosetup/$toolVersion/tools.innosetup.$toolVersion.nupkg" -OutFile $package
    Expand-Archive $package $tool -Force
}
foreach ($file in $compiler, (Join-Path $tool 'tools\ISCmplr.dll')) {
    $signature = Get-AuthenticodeSignature $file
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN=Pyrsys B\.V\.') { throw "$file is not signed by the makers of Inno Setup." }
}

# The programs say which commit they are made from, and whether anything was changed since.
$commit = git -C $project rev-parse HEAD
if ($LASTEXITCODE -ne 0) { throw 'The setup program is made from a Git clone, so that it can name its commit.' }
if (git -C $project status --porcelain) { $commit += '-changed' }

# No debugging files, and no folder names of this PC in the programs.
if (Test-Path $work) { Remove-Item -Recurse -Force $work }
$app = Join-Path $work 'app'
dotnet publish (Join-Path $project 'StreamyDeckyDuck.csproj') -c Release -o $app --artifacts-path (Join-Path $work 'build') --nologo -v quiet `
    -p:Installer=true -p:DebugType=none -p:DebugSymbols=false -p:Deterministic=true "-p:Commit=$commit" "-p:PathMap=$project=/src"
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

# .NET's own license and notices, from the packages that were just used.
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $HOME '.nuget\packages' }
$runtime = (Get-Content (Join-Path $app 'StreamyDeckyDuck.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
foreach ($part in $runtime) {
    $folder = Join-Path $packages "$($part.name.ToLowerInvariant()).runtime.win-x64\$($part.version)"
    foreach ($text in Get-ChildItem $folder -File | Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.TXT)?$') {
        Copy-Item $text.FullName (Join-Path $app "licenses\$($part.name)-$($text.BaseName).txt")
    }
    Write-Host "Includes $($part.name) $($part.version)"
}
Copy-Item (Join-Path $tool 'tools\license.txt') (Join-Path $app 'licenses\InnoSetup.txt')

$arguments = @("/DSource=$app", "/DOutput=$([IO.Path]::GetFullPath($Output))", "/DName=$Name", "/DCommit=$commit", '/Qp')
if ($Id) { $arguments += "/DId=$Id" }
& $compiler @arguments (Join-Path $PSScriptRoot 'setup.iss')
if ($LASTEXITCODE -ne 0) { throw 'The setup program could not be made.' }
$setup = Join-Path ([IO.Path]::GetFullPath($Output)) "$($Name -replace ' ')-Setup-0.0.1.exe"
Write-Host "Made $setup from commit $commit"
Get-FileHash $setup -Algorithm SHA256 | Select-Object -ExpandProperty Hash
