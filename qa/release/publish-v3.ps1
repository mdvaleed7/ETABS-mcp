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
 Get-ChildItem $payload.FullName -Filter "*.exe" | Sort-Object Name | ForEach-Object {"$((Get-FileHash $_.FullName).Hash) $($_.Name)"} | Set-Content (Join-Path $payload.FullName "payload-hashes.txt") -Encoding ascii
 & $Dotnet publish "src-dotnet/OptiStruct.Setup/OptiStruct.Setup.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true "-p:PayloadDirectory=$($payload.FullName)" -o (Join-Path $out "setup") --nologo
 if($LASTEXITCODE -ne 0){throw "Setup publish failed."}
 & (Join-Path $out "setup/OptiStruct-MCP-Setup.exe") --verify-payloads
 if($LASTEXITCODE -ne 0){throw "Embedded payload verification failed."}
} finally {Pop-Location}
