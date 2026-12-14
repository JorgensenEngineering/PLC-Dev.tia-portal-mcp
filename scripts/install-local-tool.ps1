[CmdletBinding()]
param(
    # Overrides the derived version: `git describe` (<tag>-local.<ahead>.g<sha>), or without a version tag
    # the project Version (<version>-local.<commits>.g<sha>).
    [ValidateNotNullOrEmpty()]
    [string] $Version,

    [ValidateNotNullOrEmpty()]
    [string] $OutputDirectory = 'artifacts/local-install',

    [ValidateNotNullOrEmpty()]
    # The TIA Portal V21.1 Openness API folder (assembly 21.1.0.0); see OpennessApiTarget.
    [string] $TiaPortalOpennessDir = 'C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48',

    # Stops running tia-mcp processes, which drops any live MCP session and project binding.
    [switch] $StopRunningServer,

    [switch] $AllowDirty,

    [switch] $SkipPackageVerification
)

# Installs the current checkout as the `tia-mcp` global tool, package JorgensenEngineering.TiaMcpServer
# (docs/development/packaging.md). nuget.org's TiaMcpServer is the upstream V21 build; both provide the
# `tia-mcp` command, so an installed TiaMcpServer is uninstalled first.
# Run from PowerShell: Git Bash rewrites /p:... MSBuild switches and breaks the version overrides.

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-Native {
    param([string] $Command, [string[]] $Arguments)

    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "'$Command $($Arguments -join ' ')' failed with exit code $LASTEXITCODE."
    }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot
try {
    if (-not $AllowDirty -and (git status --porcelain)) {
        throw 'Working tree is not clean. Commit or stash changes, or pass -AllowDirty.'
    }

    if (-not (Test-Path -LiteralPath $TiaPortalOpennessDir)) {
        throw "TIA Portal V21.1 Openness assemblies not found at '$TiaPortalOpennessDir'. Pass -TiaPortalOpennessDir."
    }

    if (-not $Version) {
        # Checked first because `git describe` fails without a matching tag, and redirecting a native
        # command's stderr throws under ErrorActionPreference Stop in Windows PowerShell 5.1.
        if (git tag --list 'v[0-9]*') {
            $described = (git describe --tags --long --match 'v[0-9]*').Trim()
            if ($described -notmatch '^v?(?<base>\d+\.\d+\.\d+)-(?<ahead>\d+)-g(?<sha>[0-9a-f]+)$') {
                throw "Cannot derive a version from 'git describe' output '$described'. Pass -Version."
            }
            $Version = "$($Matches.base)-local.$($Matches.ahead).g$($Matches.sha)"
        }
        else {
            # No version tag (the fork has none): the project Version plus the commit count and hash.
            $projectVersion = (dotnet msbuild TiaMcpServer/TiaMcpServer.csproj -getProperty:Version -nologo).Trim()
            $commits = (git rev-list --count HEAD).Trim()
            $sha = (git rev-parse --short HEAD).Trim()
            if ($projectVersion -notmatch '^\d+\.\d+\.\d+$') {
                throw "Cannot derive a version (project Version '$projectVersion'). Pass -Version."
            }
            $Version = "$projectVersion-local.$commits.g$sha"
        }
    }
    Write-Host "Local package version: $Version"

    $running = @(Get-Process -Name tia-mcp -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        if (-not $StopRunningServer) {
            throw "tia-mcp is running (PID $($running.Id -join ', ')) and holds a lock on the installed exe. Stop it or pass -StopRunningServer."
        }
    }

    Invoke-Native dotnet @('restore', 'TiaMcpServer.slnx')

    Invoke-Native dotnet @(
        'pack', 'TiaMcpServer/TiaMcpServer.csproj', '-c', 'Release', '--no-restore',
        '-o', $OutputDirectory,
        "/p:Version=$Version", "/p:PackageVersion=$Version", "/p:InformationalVersion=$Version",
        '/p:IncludeSourceRevisionInInformationalVersion=false',
        '/p:UseTiaPortalReferenceStubs=false',
        "/p:TiaPortalOpennessDir=$TiaPortalOpennessDir")

    $packageId = 'JorgensenEngineering.TiaMcpServer'
    $package = Join-Path $OutputDirectory "$packageId.$Version.nupkg"
    if (-not $SkipPackageVerification) {
        & (Join-Path $PSScriptRoot 'verify-doctor-package.ps1') -PackagePath $package
    }

    if ($running.Count -gt 0) {
        Stop-Process -Id $running.Id -Force
    }

    # Both packages provide the tia-mcp command; uninstall either. Failing when neither is installed is fine.
    dotnet tool uninstall -g TiaMcpServer | Out-Null
    dotnet tool uninstall -g $packageId | Out-Null
    # --version is required: prerelease versions are otherwise ignored.
    Invoke-Native dotnet @('tool', 'install', '-g', '--add-source', $OutputDirectory, $packageId, '--version', $Version)

    Invoke-Native dotnet @('tool', 'list', '-g')
    Invoke-Native tia-mcp @('--version')

    Write-Host 'Reconnect the MCP client (e.g. /mcp in Claude Code) and re-run open_project; the previous project binding is gone.'
}
finally {
    Pop-Location
}
