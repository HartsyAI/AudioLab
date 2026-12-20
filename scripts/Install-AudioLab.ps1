# Install and start AudioLab for this Windows user. Run the same file again to launch it.
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'HartsyAI\AudioLab-DAW'),
    [switch]$NoOpen
)
$ErrorActionPreference = 'Stop'
$repository = 'https://github.com/HartsyAI/AudioLab.git'
$revision = '968cab7512ecd563e0765d9094c13d0cc806c90f'
$site = 'http://127.0.0.1:5280'
$InstallDir = [IO.Path]::GetFullPath($InstallDir)

function Test-AudioLabDesktop {
    try {
        $health = Invoke-RestMethod "$site/health" -TimeoutSec 2 -MaximumRedirection 0
    }
    catch {
        if ($_.Exception.Response) { throw 'Another service answered on port 5280. Close it before starting AudioLab.' }
        return $false
    }
    if ($health.status -ne 'ok' -or $health.apiVersion -ne 1 -or $health.door -ne 'desktop') {
        throw 'Port 5280 did not answer as AudioLab Desktop.'
    }
    return $true
}

function Open-AudioLabDesktop {
    Write-Host "AudioLab is ready at $site. If you started from Send to AudioLab, return to SwarmUI and choose Retry."
    if (!$NoOpen) { Start-Process $site }
}

if (Test-AudioLabDesktop) {
    Open-AudioLabDesktop
    return
}
if (!(Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) {
    throw 'Install Git from https://git-scm.com/downloads and run this installer again.'
}
if (!(Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue) -or
    !(dotnet --list-sdks | Where-Object { $_ -match '^10\.' })) {
    throw 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 and try again.'
}

$source = Join-Path $InstallDir 'source'
$marker = Join-Path $InstallDir 'installed.txt'
$checkout = Join-Path $InstallDir 'checkout.txt'
if ((Test-Path -LiteralPath $InstallDir) -and
    (!(Test-Path -LiteralPath $InstallDir -PathType Container) -or (Get-ChildItem -LiteralPath $InstallDir -Force | Select-Object -First 1))) {
    if (!(Test-Path -LiteralPath $checkout -PathType Leaf) -or (Get-Content -LiteralPath $checkout -Raw).Trim() -ne $revision) {
        throw "The folder $InstallDir already exists or the install was interrupted. Choose an unused -InstallDir. Nothing was overwritten."
    }
}
else {
    if (!(Test-Path -LiteralPath $InstallDir)) {
        New-Item -Path $InstallDir -ItemType Directory -ErrorAction Stop | Out-Null
    }
    git clone --no-checkout --single-branch --branch main -- $repository $source
    if ($LASTEXITCODE) { throw "Download failed. Check connectivity and try again." }
    git -C $source checkout --detach $revision
    if ($LASTEXITCODE) { throw 'Cannot check out the pinned AudioLab version.' }
    Set-Content -LiteralPath $checkout -Value $revision -Encoding Ascii
}
if (!(Test-Path -LiteralPath (Join-Path $source '.git') -PathType Container) -or
    (git -C $source remote get-url origin) -cne $repository -or (git -C $source rev-parse HEAD) -cne $revision) {
    throw 'This is not the expected AudioLab checkout. Choose an unused -InstallDir.'
}
$changes = git -C $source status --porcelain --untracked-files=all
if ($LASTEXITCODE -or $changes) { throw 'The checkout has local changes. It will be left alone.' }

$server = Join-Path $source 'src\AudioLab.Server'
$exe = Join-Path $server 'bin\Release\net10.0\AudioLab.Server.exe'
if (!(Test-Path -LiteralPath $marker) -or !(Test-Path -LiteralPath $exe -PathType Leaf)) {
    Push-Location -LiteralPath $source
    try {
        dotnet build src/AudioLab.Server -c Release
        if ($LASTEXITCODE) { throw 'Build failed. Check the .NET SDK and NuGet connectivity.' }
    }
    finally { Pop-Location }
    Set-Content -LiteralPath $marker -Value $revision -Encoding Ascii
}

if (!(Test-AudioLabDesktop)) {
    $log = Join-Path $InstallDir 'server.log'
    $errors = Join-Path $InstallDir 'errors.log'
    $start = @{
        FilePath = $exe
        WorkingDirectory = $server
        ArgumentList = @('--urls', $site, '--AudioLab:Door:Kind', 'Desktop',
            '--AudioLab:Transcription:SharedDevice', 'true', '--AudioLab:Transcription:Device', 'cpu')
        RedirectStandardOutput = $log
        RedirectStandardError = $errors
        WindowStyle = 'Hidden'
        PassThru = $true
    }
    $app = Start-Process @start
    for ($attempt = 0; $attempt -lt 60; $attempt++) {
        if ($app.HasExited) { throw "AudioLab stopped during startup. Check $errors and $log." }
        if (Test-AudioLabDesktop) {
            Write-Host "Started AudioLab (PID $($app.Id)). Stop it with Stop-Process -Id $($app.Id)."
            Open-AudioLabDesktop
            return
        }
        Start-Sleep -Milliseconds 500
    }
    throw "AudioLab has not reported ready. Check $errors and $log."
}
Open-AudioLabDesktop
