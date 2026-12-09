<#
.SYNOPSIS
Publishes self-contained Sunder ZIPs for Windows x64 and Arm64.
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string[]] $Runtime = @('win-x64', 'win-arm64')
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$project = Join-Path $repo 'WPFRobot/WPFRobot.csproj'
$destination = (New-Item -Path (Join-Path $repo 'artifacts') -ItemType Directory -Force).FullName
Add-Type -AssemblyName System.IO.Compression.FileSystem

foreach ($rid in $Runtime) {
    $staging = (New-Item -Path (Join-Path $destination ".sunder-$rid-$([guid]::NewGuid())") -ItemType Directory).FullName
    try {
        $published = Join-Path $staging 'Sunder'
        dotnet publish $project -c Release -r $rid --self-contained true -o $published
        if ($LASTEXITCODE -ne 0) {
            throw "Publish failed for $rid (exit $LASTEXITCODE)."
        }

        Copy-Item -LiteralPath (Join-Path $repo 'THIRD-PARTY-NOTICES.txt') -Destination $published
        $temporaryZip = Join-Path $staging 'Sunder.zip'
        $zip = Join-Path $destination "Sunder-$rid.zip"
        [IO.Compression.ZipFile]::CreateFromDirectory(
            $published, $temporaryZip, [IO.Compression.CompressionLevel]::Optimal, $true)
        Move-Item -LiteralPath $temporaryZip -Destination $zip -Force
        Write-Output $zip
    }
    finally {
        $resolved = (Resolve-Path -LiteralPath $staging).Path
        if ((Split-Path -Parent $resolved) -eq $destination -and (Split-Path -Leaf $resolved) -like '.sunder-*') {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
