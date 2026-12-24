<#
.SYNOPSIS
    Builds the support for old Torch plugins and copies it next to Torch2's programs in this repository.
.DESCRIPTION
    Build Torch2 first, and close its programs. The server's program is the one that the manager is set up to start.
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File LegacyTorch\Install.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File LegacyTorch\Install.ps1 -Uninstall
#>
param(
    [string]$Configuration = "Release",
    [string]$Manager = "$PSScriptRoot\..\Torch2.Manager\bin\$Configuration\net10.0",
    [string]$Website = "$PSScriptRoot\..\Torch2.Web\bin\$Configuration\net10.0",
    # The folder with Torch2.SE1.exe. Read from the manager's settings when it isn't given.
    [string]$Server,
    # Removes the support again. Worlds, plugins and their settings stay.
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"

function Find-Folder([string]$Folder, [string]$Program) {
    if (-not (Test-Path -LiteralPath (Join-Path $Folder $Program))) { throw "$Program isn't in $Folder. Build Torch2 first, or pass its folder." }
    (Resolve-Path -LiteralPath $Folder).ProviderPath
}

$Manager = Find-Folder $Manager "Torch2.Manager.exe"
$Website = Find-Folder $Website "Torch2.Web.exe"

if (-not $Server) {
    $path = "Hosts/SE1/Torch2.SE1.exe"
    $settings = Join-Path $Manager "manager.yml"
    if (Test-Path -LiteralPath $settings) {
        $line = Select-String -LiteralPath $settings -Pattern '^sE1HostPath:\s*(.+?)\s*$' | Select-Object -First 1
        if ($line) { $path = $line.Matches[0].Groups[1].Value.Trim("'", '"') }
    }
    if (-not [IO.Path]::IsPathRooted($path)) { $path = Join-Path $Manager $path }
    $Server = Split-Path -Parent $path
}
$Server = Find-Folder $Server "Torch2.SE1.exe"

$running = Get-Process Torch2.Manager, Torch2.Web, Torch2.SE1 -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and ($Manager, $Website, $Server) -contains (Split-Path -Parent $_.Path) }
if ($running) { throw "Close these programs first: $(($running | ForEach-Object { $_.Name } | Sort-Object -Unique) -join ', ')" }

if ($Uninstall) {
    $installed = "$Server\Loaders\torch", "$Manager\PluginFormats\Torch2.LegacyTorch.Format.dll", "$Website\PluginFormats\Torch2.LegacyTorch.Format.dll" |
        Where-Object { Test-Path -LiteralPath $_ }
    foreach ($item in $installed) {
        Remove-Item -LiteralPath $item -Recurse -Force
        $folder = Split-Path -Parent $item
        # Support for other kinds of plugins would be in the same folders.
        if (-not (Get-ChildItem -LiteralPath $folder -Force)) { Remove-Item -LiteralPath $folder }
    }

    if ($installed) { "Uninstalled. Removed:"; $installed | ForEach-Object { "  $_" } } else { "The support for old Torch plugins isn't installed." }
    "A server that still has a required Torch plugin won't start. Remove the plugin from it on the website."
    return
}

& dotnet build "$PSScriptRoot\LegacyTorch.slnx" -c $Configuration -v quiet -nologo
if ($LASTEXITCODE -ne 0) { throw "The build failed, so nothing was copied." }

Copy-Item "$PSScriptRoot\bin\Loaders" $Server -Recurse -Force
foreach ($folder in $Manager, $Website) { Copy-Item "$PSScriptRoot\bin\PluginFormats" $folder -Recurse -Force }

"Installed. Servers can use old Torch plugins from their next start."
"  Server:  $Server\Loaders"
"  Manager: $Manager\PluginFormats"
"  Website: $Website\PluginFormats"
