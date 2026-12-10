param([string]$MeitouPath)
$ErrorActionPreference='Stop'
$repo=$PSScriptRoot
$preferred='0.26.3-nightly.20261205.2'
if(!$MeitouPath){
 $versions=Join-Path $env:LOCALAPPDATA 'Meitou/versions'
 $MeitouPath=Join-Path $versions $preferred
 if(!(Test-Path -LiteralPath "$MeitouPath/MeitouClient.dll")){
  throw "Pass -MeitouPath pointing to your Meitou runtime folder. Recommended reference build: $preferred."
 }
}
$MeitouPath=(Resolve-Path -LiteralPath $MeitouPath).Path
if(!(Test-Path -LiteralPath "$MeitouPath/Meitou.Simulation.dll")){throw 'Not a Meitou runtime directory.'}
$sdks=@(& dotnet --list-sdks)
if($LASTEXITCODE-ne0-or$sdks.Count-eq0){throw 'Install a .NET SDK (10 or later) to build the mod.'}
$sdk=$sdks[-1]
if($sdk-notmatch '^([^ ]+) \[(.+)\]$'){throw 'Cannot determine SDK compiler location.'}
$compiler=Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$out=Join-Path $repo 'build'
New-Item -ItemType Directory -Path $out -Force|Out-Null
$refs=@(Get-ChildItem -LiteralPath $MeitouPath -Filter '*.dll'|Where-Object {
 $_.Name-cmatch '^(Meitou|0Harmony|System\.|netstandard|mscorlib)' -and $_.Name-notmatch 'Native'
}|ForEach-Object {'/r:'+$_.FullName})
$sources=@((Get-ChildItem -LiteralPath (Join-Path $repo 'src') -Filter '*.cs').FullName)
& dotnet $compiler /nologo /target:library /debug:portable /nullable:enable "/out:$out/InventoryCats.dll" @refs @sources
if($LASTEXITCODE-ne0){throw 'Compilation failed.'}
Write-Output "Built $out/InventoryCats.dll. No game or mod installation files were changed."
Get-FileHash -LiteralPath "$out/InventoryCats.dll" -Algorithm SHA256

