# Packaging and local tool install

How to build the NuGet package from a source checkout and install that local build as the
`tia-mcp` global tool.

## Local Package Build

This Jorgensen Engineering fork is not published on NuGet, so a local package build is how it is
installed. Its package id is `JorgensenEngineering.TiaMcpServer`. The nuget.org package `TiaMcpServer` is
the upstream V21 build, which cannot attach to TIA Portal V21.1; both provide the `tia-mcp` command, so
only one can be installed at a time. The scripted install below is the normal route.

Create a local tool package:

```powershell
dotnet pack TiaMcpServer\TiaMcpServer.csproj -c Release
```

Install from the generated package source (uninstall an installed upstream `TiaMcpServer` first):

```powershell
dotnet tool uninstall -g TiaMcpServer
dotnet tool install -g JorgensenEngineering.TiaMcpServer --add-source .\TiaMcpServer\bin\Release
```

Run the installed server:

```powershell
tia-mcp
```

To bind an MCP server process to a specific project, pass `--project` or set `TIA_MCP_PROJECT_PATH`:

```powershell
tia-mcp --project C:\Projects\Line.ap21
$env:TIA_MCP_PROJECT_PATH = 'C:\Projects\Line.ap21'
tia-mcp
```

`--project` creates a configured-unverified assertion. Ordinary reads never bind, switch, or open
projects. Use `bind_project` to adopt an already-open project, and `forceRebind:true` to select a
different configured or previously bound path. Use `open_project` only when opening is intended.
The current writable-mode mismatch refusal is: `TIA Portal currently has project 'A' open, but
this request targets 'B'. This operation does not switch projects implicitly. Call bind_project with
the intended projectPath and forceRebind=true to select an already-open project. You can call
open_project to switch.` Read-only instead ends with `Open the intended project in TIA Portal
before retrying.`
`get_project_status` takes no arguments and is read-only and non-binding: do not use it to switch projects. Content tools are gated on the verified binding and may also read Portal-scope global libraries of the bound Portal; with no verified binding (a configured `--project` is grounded by status first) they fail closed with `binding_conflict`; call `bind_project` first.
Reattachment may show TIA's human-answerable Openness access dialog; worker ownership does not
survive detach. Project-tree cursors reject any binding change, including switching away and back.


## Installing a local branch build as the `tia-mcp` global tool

### Prerequisites

- TIA Portal V21.1 installed with Openness enabled, so real `Siemens.Engineering*.dll`
  compile references exist at `TiaPortalOpennessDir` (defaults to
  `C:\Program Files\Siemens\Automation\Portal V21.1\PublicAPI\V21.1\net48`,
  see `Directory.Build.props`).
- Run all `dotnet` commands in **PowerShell, not Git Bash**. MSYS/Git Bash rewrites
  leading `/p:...` MSBuild switches as path-like tokens and drops the `/`, which
  breaks `dotnet pack`'s version overrides silently (MSB1008 or wrong version).

### Scripted install

`scripts/install-local-tool.ps1` runs steps 2-7 below (version, restore, pack, package
verification, tool swap, version check). It refuses to run on a dirty tree or while `tia-mcp`
is running unless you pass `-AllowDirty` or `-StopRunningServer`:

```powershell
./scripts/install-local-tool.ps1 -StopRunningServer
```

### Steps

1. **Check out the branch/commit you want to test** and make sure the working tree
   is clean (`git status`).

2. **Compute a local package version.** With a release tag the convention is
   `<latest tag>-local.<commits ahead>.g<short sha>`. The fork has no release tags, so the script uses
   the project `Version` with the total commit count and short hash instead
   (`1.0.0-local.<commits>.g<short sha>`):

   ```powershell
   git describe --tags --long --match 'v[0-9]*'   # release tags only; fails in the fork
   git rev-list --count HEAD; git rev-parse --short HEAD
   # 812 and 49ab8d0  ->  version = 1.0.0-local.812.g49ab8d0
   ```

3. **Restore and pack** just the host project (this also builds and embeds the
   net48 Openness worker via the `BuildOpennessWorker`/`CopyOpennessWorker` MSBuild
   targets in `TiaMcpServer.csproj`):

   ```powershell
   cd <your clone of the fork>
   dotnet restore TiaMcpServer.slnx

   $version = "1.0.0-local.812.g49ab8d0"   # from step 2
   dotnet pack TiaMcpServer/TiaMcpServer.csproj -c Release --no-restore `
     -o ./artifacts/phase5-install `
     /p:Version=$version /p:PackageVersion=$version /p:InformationalVersion=$version `
     /p:IncludeSourceRevisionInInformationalVersion=false
   ```

   Confirm the build log shows `UseTiaPortalReferenceStubs=false` — that means it
   linked against the real local TIA Portal assemblies, not the CI-only stubs in `ref/`.

4. **Verify the package layout** (same check CI runs before publishing):

   ```powershell
   ./scripts/verify-doctor-package.ps1 -PackagePath ./artifacts/phase5-install/JorgensenEngineering.TiaMcpServer.$version.nupkg
   ```

5. **Stop the running `tia-mcp.exe`.** If an MCP client (Claude Code, etc.) currently
   has the `tia-portal` server open, its worker process holds a file lock on the
   installed exe and blocks uninstall/reinstall. This also drops any active TIA
   Portal project binding for that session.

   ```powershell
   Get-Process -Name tia-mcp -ErrorAction SilentlyContinue | Format-Table Id,Path
   Stop-Process -Name tia-mcp -Force
   ```

6. **Swap the global tool.** `dotnet tool install` ignores prerelease versions
   unless you pin one explicitly, so pass `--version`. Uninstall whichever package currently provides
   `tia-mcp` (the upstream `TiaMcpServer` or an earlier fork build):

   ```powershell
   dotnet tool uninstall -g TiaMcpServer
   dotnet tool uninstall -g JorgensenEngineering.TiaMcpServer
   dotnet tool install -g --add-source ./artifacts/phase5-install JorgensenEngineering.TiaMcpServer --version $version
   ```

7. **Verify:**

   ```powershell
   dotnet tool list -g
   tia-mcp --version
   ```

   Both should show your local version string, not a published release.

8. **Reconnect the MCP client.** Killing the old process in step 5 disconnects any
   live MCP session using it. Reconnect/restart the `tia-portal` server in your
   client (e.g. Claude Code's `/mcp` reconnect, or restart the client) to pick up
   the new binary, then use `bind_project` for an already-open project — the previous binding is gone.

### Removing the tool

```powershell
dotnet tool uninstall -g JorgensenEngineering.TiaMcpServer
```

There is no published fork release to revert to. Installing nuget.org's `TiaMcpServer` instead gives the
upstream V21 build, which does not work with TIA Portal V21.1.
