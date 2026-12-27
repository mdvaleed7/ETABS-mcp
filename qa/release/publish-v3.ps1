param([Parameter(Mandatory)][string]$OutputDirectory,[string]$Dotnet="dotnet")
$ErrorActionPreference="Stop"
$repo=(Resolve-Path (Join-Path $PSScriptRoot "../..")).Path
if(Test-Path $OutputDirectory){throw "Output must be a new directory."}
$out=(New-Item -ItemType Directory -Path $OutputDirectory).FullName
$payload=New-Item -ItemType Directory (Join-Path $out "payload")
Push-Location $repo
try {
 foreach($pair in @(@("EtabsMcp.Server","etabs-mcp"),@("SafeMcp.Server","safe-mcp"))){
  $app=$pair[0]; $name=$pair[1]
  $target=Join-Path $out $app
  & $Dotnet publish "src-dotnet/$app/$app.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $target --nologo
  if($LASTEXITCODE -ne 0){throw "Publish failed: $app"}
  Copy-Item -LiteralPath (Join-Path $target "$name.exe") -Destination $payload.FullName
 }
 $chatgpt=Join-Path $out "ChatGPT-Desktop"
 $marketplace=Join-Path $chatgpt ".agents/plugins"
 $plugins=Join-Path $chatgpt "plugins"
 New-Item -ItemType Directory -Path $marketplace,$plugins | Out-Null
 $entries=@()
 foreach($pair in @(@("etabs-mcp","optistruct-etabs","OptiStruct ETABS MCP","etabs"),@("safe-mcp","optistruct-safe","OptiStruct SAFE MCP","csi-safe"))){
  $exe=$pair[0];$slug=$pair[1];$display=$pair[2];$key=$pair[3]
  $plugin=Join-Path $plugins $slug
  New-Item -ItemType Directory -Path (Join-Path $plugin "bin") | Out-Null
  Copy-Item -LiteralPath (Join-Path $payload "$exe.exe") -Destination (Join-Path $plugin "bin/$exe.exe")
  @{ '$schema'='https://agent-plugins.org/schemas/1.0.0/plugin.schema.json';name=$slug;version='3.0.4';description="$display for local CSI desktop workflows.";extensions=@{ 'com.openai'=@{ interface=@{displayName=$display;shortDescription='Local CSI MCP over stdio';category='Engineering'} } } } |
   ConvertTo-Json -Depth 10 | Set-Content (Join-Path $plugin "plugin.json") -Encoding utf8
  @{ '$schema'='https://agent-plugins.org/schemas/1.0.0/mcp.schema.json';mcpServers=@{ $key=@{type='stdio';command='${PLUGIN_ROOT}/bin/'+$exe+'.exe';args=@('--stdio');cwd='${PLUGIN_ROOT}'} } } |
   ConvertTo-Json -Depth 10 | Set-Content (Join-Path $plugin "mcp.json") -Encoding utf8
  $entries+=@{name=$slug;source=@{source='local';path="./plugins/$slug"};policy=@{installation='AVAILABLE';authentication='ON_INSTALL'};category='Engineering'}
 }
 @{name='optistruct-csi';interface=@{displayName='OptiStruct CSI MCP'};plugins=$entries} |
  ConvertTo-Json -Depth 10 | Set-Content (Join-Path $marketplace "marketplace.json") -Encoding utf8
 @'
OptiStruct MCP for ChatGPT Desktop

This folder contains two local stdio plugins and their self-contained server executables.
Open this folder as a repository in ChatGPT Desktop, restart the app, then choose the
OptiStruct CSI MCP marketplace in Plugins Directory and install ETABS, SAFE, or both.
Use a local thread. ChatGPT Web does not launch these local Windows executables.

The MCP servers attach only to the local CSI application. Review every tool call in
ChatGPT and use a licensed test model for initial checks.
'@ | Set-Content (Join-Path $chatgpt "README.txt") -Encoding utf8
 foreach($plugin in Get-ChildItem $plugins -Directory){
  $manifest=Get-Content (Join-Path $plugin.FullName "plugin.json") -Raw | ConvertFrom-Json
  $mcp=Get-Content (Join-Path $plugin.FullName "mcp.json") -Raw | ConvertFrom-Json
  $server=$mcp.mcpServers.PSObject.Properties.Value
  if(-not $manifest.name -or $server.type -ne "stdio" -or $server.args[0] -ne "--stdio" -or
     -not (Test-Path (Join-Path $plugin.FullName ($server.command -replace '^\$\{PLUGIN_ROOT\}/','')))){
   throw "ChatGPT Desktop plugin validation failed: $($plugin.Name)"
  }
 }
 $chatgptZip=Join-Path $out "OptiStruct-ChatGPT-Desktop.zip"
 Compress-Archive -Path (Join-Path $chatgpt "*") -DestinationPath $chatgptZip
 Get-FileHash $chatgptZip -Algorithm SHA256 | ForEach-Object {"$($_.Hash)  $([IO.Path]::GetFileName($chatgptZip))"} | Set-Content (Join-Path $out "OptiStruct-ChatGPT-Desktop.sha256") -Encoding ascii
 Get-ChildItem $payload.FullName -Filter "*.exe" | Sort-Object Name | ForEach-Object {"$((Get-FileHash $_.FullName).Hash) $($_.Name)"} | Set-Content (Join-Path $payload.FullName "payload-hashes.txt") -Encoding ascii
 & $Dotnet publish "src-dotnet/OptiStruct.Setup/OptiStruct.Setup.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true "-p:PayloadDirectory=$($payload.FullName)" -o (Join-Path $out "setup") --nologo
 if($LASTEXITCODE -ne 0){throw "Setup publish failed."}
 & (Join-Path $out "setup/OptiStruct-MCP-Setup.exe") --verify-payloads
 if($LASTEXITCODE -ne 0){throw "Embedded payload verification failed."}
 Get-FileHash (Join-Path $out "setup/OptiStruct-MCP-Setup.exe") -Algorithm SHA256 | ForEach-Object {"$($_.Hash)  OptiStruct-MCP-Setup.exe"} | Set-Content (Join-Path $out "setup/OptiStruct-MCP-Setup.sha256") -Encoding ascii
 @(
  (Join-Path $out "setup/OptiStruct-MCP-Setup.exe"),
  (Join-Path $out "payload/etabs-mcp.exe"),
  (Join-Path $out "payload/safe-mcp.exe"),
  $chatgptZip
 ) | ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash)  $([IO.Path]::GetFileName($_))" } | Set-Content (Join-Path $out "SHA256SUMS.txt") -Encoding ascii
} finally {Pop-Location}
