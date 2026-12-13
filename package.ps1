$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$zipPath="$pwd\release\GENLINK.zip"
$installer=Get-Item release/GENLINK-Setup.exe
$server=Get-Item out/server/genlink-hub
$files=[ordered]@{}
foreach($file in 'README.md','LICENSE','build.ps1','package.ps1','.gitignore'){
    $files[$file]=Get-Item -Force $file
}
foreach($folder in 'desktop','checks','ui-check','network','server','docs','packaging','redist','out/client/licenses'){
    foreach($file in Get-ChildItem -LiteralPath $folder -Recurse -File -Force){
        $path=[IO.Path]::GetRelativePath($pwd.Path,$file.FullName).Replace('\','/')
        if($path -match '/(obj|bin|vendor)/' -or $path -match '(?:^|/)\.env$' -or $path -match '^network/.*\.exe$'){continue}
        $files[$path.Replace('out/client/licenses/','licenses/') ]=$file
    }
}
$files['GENLINK-Setup.exe']=$installer
$files['bin/genlink-hub']=$server
foreach($name in 'network/go.mod','network/cmd/hub/main.go','server/compose.yaml','server/.env.example','desktop/mark.ico','redist/driver/tap0901.cat'){
    if(!$files.Contains($name)){throw "Missing $name"}
}
$stream=[IO.File]::Open($zipPath,[IO.FileMode]::Create)
$zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
try{
    $list=foreach($name in $files.Keys){
        $file=$files[$name]
        $level=if($name.EndsWith('.exe')){[IO.Compression.CompressionLevel]::NoCompression}else{[IO.Compression.CompressionLevel]::Optimal}
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file.FullName,$name,$level)|Out-Null
        (Get-FileHash -LiteralPath $file.FullName).Hash.ToLowerInvariant()+'  '+$name
    }
    $entry=$zip.CreateEntry('SHA256SUMS')
    $writer=[IO.StreamWriter]::new($entry.Open(),[Text.UTF8Encoding]::new($false))
    $writer.NewLine=[char]10
    foreach($line in $list){$writer.WriteLine($line)}
    $writer.Dispose()
}finally{$zip.Dispose();$stream.Dispose()}
$read=[IO.Compression.ZipFile]::OpenRead($zipPath)
try{
    if($read.Entries.Count -ne ($files.Count+1)){throw "Incorrect entry count"}
    foreach($entry in $read.Entries){
        if($entry.FullName -eq 'SHA256SUMS'){continue}
        $s=$entry.Open()
        try{
            $hash=(Get-FileHash -InputStream $s).Hash.ToLowerInvariant()
            if(($hash+'  '+$entry.FullName) -notin $list){throw "Checksum mismatch $($entry.FullName)"}
        }finally{$s.Dispose()}
    }
    Write-Output "Validated $($read.Entries.Count) entries"
}finally{$read.Dispose()}
$hashes=Get-FileHash -LiteralPath $installer.FullName,$zipPath
$hashes |ForEach-Object {$_.Hash.ToLowerInvariant()+'  '+(Split-Path -Leaf $_.Path)}|Set-Content -Encoding ascii release/SHA256SUMS.txt
Get-Content release/SHA256SUMS.txt
