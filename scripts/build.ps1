param([switch]$SkipRestore)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
py -3 (Join-Path $root 'tools/prepare.py') --source (Join-Path $root '.build/source')
$project = Join-Path $root '.build/stage/v2rayN/v2rayN.Windows/v2rayN.Windows.csproj'
$args = @('publish',$project,'-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:DebugType=None','-p:DebugSymbols=false','-o',(Join-Path $root 'dist'))
if($SkipRestore){ $args += '--no-restore' }
dotnet @args
