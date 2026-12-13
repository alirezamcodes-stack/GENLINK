param([string]$Compiler="",[switch]$SkipTests,[switch]$Offline)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
if(Test-Path .tools/go/bin/go.exe){
    $env:PATH="$pwd\.tools\go\bin;"+$env:PATH
    $env:GOPATH="$pwd\.tools\gopath"
    $env:GOCACHE="$pwd\.tools\gocache"
}
if(Test-Path .tools/dotnet/dotnet.exe){
    $env:PATH="$pwd\.tools\dotnet;"+$env:PATH
    $env:NUGET_PACKAGES="$pwd\.tools\nuget"
    $env:DOTNET_CLI_HOME="$pwd\.tools"
}
if(!$Compiler){
    $Compiler=@("$pwd\.tools\compiler\ISCC.exe","$([Environment]::GetFolderPath('ProgramFilesX86'))\Inno Setup 6\ISCC.exe","$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |Where-Object {Test-Path $_}|Select-Object -First 1
}
if(!$Compiler){throw 'Pass -Compiler with the full path to ISCC.exe (Inno Setup 6.4.3)'}
function Check-BuildExit {if($LASTEXITCODE -ne 0){throw "Command failed with exit code $LASTEXITCODE"}}
foreach($file in 'tap0901.cat','tap0901.sys','tapctl.exe'){
    if((Get-AuthenticodeSignature "redist/driver/$file").Status -ne 'Valid'){throw "Check driver signature on $file"}
}
if(Test-Path out/client){Remove-Item -Recurse -Force out/client}
New-Item -ItemType Directory -Force out/client/licenses,out/server,release |Out-Null
$restore=@()
if($Offline){$restore+='--no-restore'}
if(!$SkipTests){
    dotnet run --project checks/Checks.csproj @restore
    Check-BuildExit
}
dotnet publish desktop/Warfynx.csproj -c Release -o out/client @restore
Check-BuildExit
Push-Location network
try{
    if(!$SkipTests){
        go test -count=1 -v ./...
        Check-BuildExit
        go vet ./...
        Check-BuildExit
    }
    go build -trimpath -ldflags '-s -w' -o ../out/client/Genlink.Engine.exe ./cmd/engine
    Check-BuildExit
    $modules=go list -deps -f '{{with .Module}}{{if not .Main}}{{.Path}}|{{.Dir}}{{end}}{{end}}' ./cmd/engine ./cmd/hub | Sort-Object -Unique
    Check-BuildExit
    foreach($line in $modules){
        if(!$line){continue}
        $mod,$dir=$line.Split('|')
        if(!$dir){continue}
        foreach($file in (Get-ChildItem -LiteralPath $dir -File|Where-Object Name -Match '^(LICENSE|COPYING|NOTICE)')){
            Copy-Item -Force -LiteralPath $file.FullName -Destination ("../out/client/licenses/"+$mod.Replace('/','_')+"-"+$file.Name+".txt")
        }
    }
    $env:GOOS='linux'
    $env:GOARCH='amd64'
    $env:CGO_ENABLED='0'
    go build -trimpath -ldflags '-s -w' -o ../out/server/genlink-hub ./cmd/hub
    Check-BuildExit
}finally{
    Remove-Item Env:GOOS,Env:GOARCH,Env:CGO_ENABLED -ErrorAction SilentlyContinue
    Pop-Location
}
& $Compiler /Qp packaging/Setup.iss
Check-BuildExit
$setupHash = Get-FileHash release/GENLINK-Setup.exe
($setupHash.Hash.ToLowerInvariant() + '  GENLINK-Setup.exe') | Set-Content -Encoding ascii release/SHA256SUMS.txt
$setupHash
