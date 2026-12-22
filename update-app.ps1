# Builds StreamyDeckyDuck, puts it in the app folder and starts it from there.
# "Start with Windows" uses that copy, so building in the project never breaks it.
$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot 'app'
$program = Join-Path $app 'StreamyDeckyDuck.exe'

dotnet build (Join-Path $PSScriptRoot 'StreamyDeckyDuck.csproj') -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'The build failed, so nothing was changed.' }

$built = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows'
$quit = Start-Process (Join-Path $built 'StreamyDeckyDuck.exe') -ArgumentList '--quit' -Wait -PassThru
if ($quit.ExitCode -ne 0) { throw 'The running copy did not close. Quit it from its icon near the clock, then try again.' }

# Plugins that were added to the app folder by hand stay.
New-Item -ItemType Directory -Force $app | Out-Null
Copy-Item (Join-Path $built '*') $app -Recurse -Force

explorer.exe $program   # started by Explorer, so it does not close with this window
Write-Host "Updated and started $program"
