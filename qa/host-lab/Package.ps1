# Package one reviewed, framework-only x64 plugin from a saved build_and_verify_plugin response.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuildJson,[Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$envelope=Get-Content -Raw -Encoding UTF8 -LiteralPath $BuildJson | ConvertFrom-Json
$b=$envelope.data
$v=$b.contract_verification
if ($envelope.status -ne 'ok' -or !$b.build_succeeded -or !$b.ready_for_csi_tools_menu -or $b.configuration -cne 'Release' -or
    $b.target -cne 'net8.0-windows' -or $b.platform -cne 'x64' -or $v.HasWpfUiDeployed -or $v.RedistributedProprietaryCsiDll -or
    !$v.HasCPluginContract -or !$v.HasMainMethod -or !$v.HasInfoMethod -or $v.MissingDependencies.Count -or $v.Warnings.Count) {
    throw 'Resolve contract, framework, platform and dependency warnings before packaging.'
}
$dll=Get-Item -LiteralPath $b.plugin_dll_path
$name=$dll.BaseName
$api=Get-Item -LiteralPath $b.inspected_api
if ($name -notmatch '^[A-Za-z][A-Za-z0-9_]+$' -or $api.Name -notin 'ETABSv1.dll','SAFEv1.dll' -or
    $api.VersionInfo.FileVersion -ne $b.api_version -or (Get-FileHash -LiteralPath $dll.FullName).Hash -ne $b.sha256) { throw 'Unrecognized or changed build.' }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new package directory.' }
$files=@("$name.dll","$name.deps.json","$name.runtimeconfig.json")
$inputs=foreach($file in $files) { Get-Item -LiteralPath (Join-Path $dll.DirectoryName $file) }
foreach ($file in (Get-ChildItem -LiteralPath $dll.DirectoryName -Force)) {
    if ($file.PSIsContainer -or $file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint) -or
        ($file.Name -notin $files -and $file.Name -ne "$name.pdb")) {
        throw "Unexpected output $($file.Name). Use a clean build and review all dependencies."
    }
}
$package=New-Item -ItemType Directory -Path $OutputDirectory
$hashes=foreach ($file in $inputs) {
    $dest=Join-Path $package.FullName $file.Name
    [IO.File]::Copy($file.FullName,$dest,$false)
    $hash=(Get-FileHash -LiteralPath $dest).Hash
    if($hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash -or ($file.Name -eq $dll.Name -and $hash -ne $b.sha256)) {throw 'Changed while copying.'}
    "$hash  $($file.Name)"
}
$hashes | Set-Content -LiteralPath (Join-Path $package.FullName 'SHA256SUMS.txt') -Encoding ASCII
@"
$name for $($api.Directory.Name), x64, .NET 8 Desktop Runtime
Built against $($api.Name) $($b.api_version). Use a licensed CSI installation.
Check the hashes and provenance. Keep all three runtime files together in a new local directory.
Save your work and use a disposable copy. Open Tools > Add/Show Plugins in the target host.
Browse to $name.dll and use $name as the plugin name. Choose an unused menu label.
Launch, inspect errors, close, and repeat. Remove only your entry via the same dialog.
Exit the host before replacing files. No vendor DLL is included.
Build checks alone establish neither runtime compatibility nor design approval.
"@ | Set-Content -LiteralPath (Join-Path $package.FullName 'INSTALL.txt') -Encoding UTF8
$hashes
