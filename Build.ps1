<#
.SYNOPSIS
    Builds and tests Torch2, and makes the zip files to install. The build pipeline runs this too.
.DESCRIPTION
    Needs the .NET 10 SDK on Windows. The results are in the Output folder.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Build.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File Build.ps1 -GameCache C:\Caches\torch2-se -Version 1.0.0.25
#>
param(
    # Shown by the programs and in the names of the zip files.
    [string]$Version = "1.0.0",
    # Downloads and updates the game here with SteamCMD. Without it, Torch2.SE1\DedicatedServer64 has to exist.
    [string]$GameCache,
    # Steam branch of the game, with its password after a space if it has one. Empty for the normal release.
    [string]$GameBranch
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) $($args[1]) failed." }
}

function Update-Game([string]$Cache, [string]$Branch) {
    # The name becomes part of a path and of SteamCMD's command line.
    if ($Branch -and $Branch -notmatch '^\w[\w.-]*( [^\s"+-][^\s"]*)?$') { throw "That isn't a Steam branch." }
    $name, $password = $Branch -split ' '

    $steam = Join-Path $Cache "SteamCMD\steamcmd.exe"
    if (-not (Test-Path -LiteralPath $steam)) {
        New-Item -ItemType Directory -Force (Split-Path -Parent $steam) | Out-Null
        $zip = Join-Path $Cache "steamcmd.zip"
        Invoke-WebRequest -UseBasicParsing "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip" -OutFile $zip
        Expand-Archive -LiteralPath $zip -DestinationPath (Split-Path -Parent $steam) -Force
        Remove-Item -LiteralPath $zip
    }

    $folder = Join-Path $Cache "GameServer-$(if ($name) { $name } else { 'public' })"
    # A link lets this share the copy of another repository's build. SteamCMD gets the real path.
    $link = Get-Item -LiteralPath $folder -ErrorAction SilentlyContinue
    if ($link.LinkType) { $folder = @($link.Target)[0] }
    $manifest = Join-Path $folder "steamapps\appmanifest_298740.acf"
    $arguments = "+@ShutdownOnFailedCommand", "1", "+@NoPromptForPassword", "1", "+force_install_dir", $folder, "+login", "anonymous", "+app_update", "298740"
    if ($name) { $arguments += "-beta", $name }
    if ($password) { $arguments += "-betapassword", $password }
    # The first start of SteamCMD can end with an error after it updated itself. It also ends with 7 after some successful updates.
    foreach ($try in 1..3) {
        & $steam @arguments +quit | Out-Host
        $installed = (Test-Path -LiteralPath $manifest) -and (Select-String -LiteralPath $manifest -Pattern '"StateFlags"\s+"4"' -Quiet)
        if ($LASTEXITCODE -eq 0 -or ($LASTEXITCODE -eq 7 -and $installed)) { return Join-Path $folder "DedicatedServer64" }
    }
    throw "SteamCMD couldn't update the game."
}

Set-Location $PSScriptRoot
$env:Torch2Version = $Version # Directory.Build.props reads it.
$output = "$PSScriptRoot\Output"
$results = "$output\TestResults"
$stage = "$PSScriptRoot\obj\package"
$game = "$PSScriptRoot\Torch2.SE1\DedicatedServer64"

if ($GameCache) {
    # Runners on the same machine can share the folder, and the game's files must not change during a build.
    New-Item -ItemType Directory -Force $GameCache | Out-Null
    $giveUp = (Get-Date).AddHours(1)
    while (-not $lock) {
        try { $lock = [IO.File]::Open((Join-Path $GameCache "in-use.lock"), "OpenOrCreate", "ReadWrite", "None") }
        catch [IO.IOException] {
            if ((Get-Date) -gt $giveUp) { throw }
            "Another build is using $GameCache. Waiting..."
            Start-Sleep 10
        }
    }

    $source = Update-Game $GameCache $GameBranch
    if (-not (Test-Path -LiteralPath "$source\Sandbox.Game.dll")) { throw "SteamCMD didn't put the game's files in $source." }
    $link = Get-Item -LiteralPath $game -ErrorAction SilentlyContinue
    if ($link -and -not $link.LinkType) { throw "$game is a real folder. Remove it to use -GameCache." }
    # Removes only the link, not the files behind it.
    if ($link) { [IO.Directory]::Delete($game) }
    New-Item -ItemType Junction -Path $game -Target $source | Out-Null
}
if (-not (Test-Path -LiteralPath "$game\Sandbox.Game.dll")) { throw "The game's files aren't in $game. Pass -GameCache, or run the Setup file." }

# So that nothing from an earlier build gets into the packages.
foreach ($folder in $stage, $output, "$PSScriptRoot\LegacyTorch\bin\Loaders", "$PSScriptRoot\LegacyTorch\bin\PluginFormats") {
    if (Test-Path -LiteralPath $folder) { Remove-Item -LiteralPath $folder -Recurse -Force }
}
New-Item -ItemType Directory -Force $stage, $results | Out-Null

Invoke-Dotnet build Torch2.slnx -c Release -v minimal -nologo
Invoke-Dotnet build LegacyTorch\LegacyTorch.slnx -c Release -v minimal -nologo

# All test projects at the same time. Each one writes to its own file, so the output stays readable.
$runs = foreach ($project in Get-ChildItem Tests, LegacyTorch -Recurse -Filter *.Tests.csproj) {
    $name = $project.BaseName
    $arguments = "test `"$($project.FullName)`" -c Release --no-build --logger `"trx;LogFileName=$name.trx`" --results-directory `"$results`""
    $process = Start-Process dotnet $arguments -NoNewWindow -PassThru -RedirectStandardOutput "$results\$name.log" -RedirectStandardError "$results\$name.errors.log"
    $null = $process.Handle # Without this, the exit code is lost.
    [pscustomobject]@{ Name = $name; Process = $process }
}
if (-not $runs) { throw "No tests were found." }
foreach ($run in $runs) {
    $run.Process.WaitForExit()
    Get-Content -LiteralPath "$results\$($run.Name).log", "$results\$($run.Name).errors.log"
}
$failed = @($runs | Where-Object { $_.Process.ExitCode -ne 0 })
if ($failed) { throw "Tests failed: $($failed.Name -join ', ')" }

Invoke-Dotnet publish Torch2.Web\Torch2.Web.csproj -c Release -o "$stage\Website" -v minimal -nologo
foreach ($system in "win-x64", "linux-x64") {
    Invoke-Dotnet publish Torch2.Manager\Torch2.Manager.csproj -c Release -r $system --self-contained false -o "$stage\Manager-$system" -v minimal -nologo
}
# The place where the manager looks for the server's program.
Invoke-Dotnet publish Torch2.SE1\Torch2.SE1.csproj -c Release -o "$stage\Manager-win-x64\Hosts\SE1" -v minimal -nologo
# Off until somebody installs it on the website. The programs only learn to read these plugins.
Copy-Item LegacyTorch\bin\Loaders "$stage\Manager-win-x64\AddOns" -Recurse
foreach ($program in "Website", "Manager-win-x64") { Copy-Item LegacyTorch\bin\PluginFormats "$stage\$program" -Recurse }
New-Item -ItemType Directory "$stage\LegacyTorch" | Out-Null
Copy-Item LegacyTorch\bin\Loaders, LegacyTorch\bin\PluginFormats "$stage\LegacyTorch" -Recurse
# The licences of the libraries ask for their text next to the programs.
foreach ($folder in Get-ChildItem $stage -Directory) { Copy-Item LICENSE, THIRD-PARTY-NOTICES.md, LGPL-2.1.txt $folder.FullName }

# The game's files aren't ours to give away.
$gameFiles = @(Get-ChildItem $stage -Recurse -File | Where-Object { Test-Path -LiteralPath "$game\$($_.Name)" } | Where-Object { $_.Name -match '^(Sandbox|SpaceEngineers|VRage|Havok)' })
if ($gameFiles) { throw "The game's files got into the packages: $($gameFiles.FullName -join ', ')" }

$wrong = @(Get-ChildItem $stage -Recurse -File -Include Torch2*.exe, Torch2*.dll, Torch*.dll | Where-Object { $_.VersionInfo.FileVersion -ne $Version.Split("-")[0] })
if ($wrong) { throw "These files don't have version ${Version}: $($wrong.FullName -join ", ")" }

foreach ($folder in Get-ChildItem $stage -Directory) {
    $zip = "$output\Torch2-$($folder.Name)-$Version.zip"
    # Not CreateFromDirectory, because Windows PowerShell writes backslashes with it, which Linux can't unpack.
    $archive = [IO.Compression.ZipFile]::Open($zip, "Create")
    try {
        foreach ($file in Get-ChildItem $folder.FullName -Recurse -File) {
            $entry = $file.FullName.Substring($folder.FullName.Length + 1).Replace("\", "/")
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entry) | Out-Null
        }
    }
    finally { $archive.Dispose() }
    "{0}  {1:N1} MB" -f $zip, ((Get-Item -LiteralPath $zip).Length / 1MB)
}
