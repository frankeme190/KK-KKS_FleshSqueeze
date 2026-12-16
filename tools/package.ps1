param([switch]$VerifyOnly)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$dist=Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'
$files=@{}
$version=$null
foreach($platform in 'KK','KKS'){
    $dll=$platform+'_FleshSqueeze.dll'
    $names=@($dll,'FleshSqueeze.assets')
    if($platform -eq 'KK'){$names+='System.ServiceModel.Web.dll'}
    foreach($name in $names){
        $item=Get-Item -LiteralPath (Join-Path $dist "$platform/$name")
        if(!$item.Length){throw "Empty file: $item"}
        $files["$platform/BepInEx/plugins/FleshSqueeze/$name"]=$item.FullName
        if($name -eq $dll){
            $current=$item.VersionInfo.ProductVersion
            if($current -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$' -or ($version -and $version -ne $current)){throw "Invalid or mismatched version: $current"}
            $version=$current
        }
    }
}
$folder=Join-Path $dist 'packages'
$path=Join-Path $folder "FleshSqueeze-$version-KK-KKS.zip"
$temp=$path
if(!$VerifyOnly){
    New-Item -ItemType Directory -Force -Path $folder | Out-Null
    $temp=$path+'.'+[guid]::NewGuid().ToString('N')
    $zip=[IO.Compression.ZipFile]::Open($temp,'Create')
    try{
        foreach($key in ($files.Keys | Sort-Object)){
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$files[$key],$key) | Out-Null
        }
    }finally{$zip.Dispose()}
}
$zip=[IO.Compression.ZipFile]::OpenRead($temp)
try{
    if($zip.Entries.Count -ne $files.Count){throw 'Unexpected archive contents'}
    foreach($key in $files.Keys){
        $entry=$zip.GetEntry($key)
        if(!$entry){throw "Missing entry: $key"}
        $stream=$entry.Open()
        try{$hash=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash}finally{$stream.Dispose()}
        if($hash -ne (Get-FileHash -LiteralPath $files[$key] -Algorithm SHA256).Hash){throw "Hash mismatch: $key"}
    }
}finally{$zip.Dispose()}
if(!$VerifyOnly){Move-Item -LiteralPath $temp -Destination $path -Force}
Write-Output "PASS $path"
